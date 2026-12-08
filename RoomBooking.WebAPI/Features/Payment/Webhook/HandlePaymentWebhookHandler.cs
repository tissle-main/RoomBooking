using ErrorOr;
using Mediator;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Email.Options;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public sealed class HandlePaymentWebhookHandler(
    AppDbContext thisDbContext,
    IBookingEmailFactory thisEmailFactory,
    ISupportEmailFactory thisSupportEmailFactory,
    IOptions<SupportEmailOptions> thisSupportEmailOptions,
    TimeProvider thisTimeProvider,
    ILogger<HandlePaymentWebhookHandler> thisLogger
) : ICommandHandler<HandlePaymentWebhookCommand, ErrorOr<PaymentWebhookResponse>>
{
    private const int SqlUniqueConstraintViolation = 2627;
    private const int SqlUniqueIndexViolation = 2601;

    #region ICommandHandler<HandlePaymentWebhookCommand, ErrorOr<PaymentWebhookResponse>>
    /// <summary>
    /// Processes the event in one transaction under the lock of the booking's room (<see cref="RoomLock"/>), the same lock creating a
    /// booking and paying again take: a success checks the period and confirms the booking while no other request can take it.
    /// Failures take the lock too, so every event follows one path; the room is held only for a few milliseconds.
    /// </summary>
    public async ValueTask<ErrorOr<PaymentWebhookResponse>> Handle(HandlePaymentWebhookCommand command, CancellationToken cancellationToken)
    {
        //A quick answer to a repeated delivery without taking the lock; checked again under the lock.
        if(await IsProcessedAsync(command.EventId, cancellationToken))
        {
            return Duplicate(command.EventId);
        }

        //A booking never moves to another room, so its room can be read before the lock.
        Guid? roomId = await thisDbContext.PaymentAttempts.AsNoTracking()
            .Where(a => a.ProviderPaymentId == command.PaymentId)
            .Select(a => (Guid?)a.Booking!.RoomId)
            .FirstOrDefaultAsync(cancellationToken);
        if(roomId is null)
        {
            return UnknownPayment(command);
        }

        return await thisDbContext.ExecuteUnderRoomLockAsync(
            roomId.Value,
            (_, attemptCancellationToken) => ApplyAsync(command, attemptCancellationToken),
            cancellationToken
        );
    }
    #endregion

    private async Task<bool> IsProcessedAsync(string eventId, CancellationToken cancellationToken)
    {
        return await thisDbContext.PaymentWebhookEvents.AnyAsync(e => e.ProviderEventId == eventId, cancellationToken);
    }

    private PaymentWebhookResponse Duplicate(string eventId)
    {
        thisLogger.LogInformation("Payment webhook event {EventId} was already processed.", eventId);
        return new PaymentWebhookResponse(eventId, PaymentWebhookOutcome.Duplicate);
    }

    private Error UnknownPayment(HandlePaymentWebhookCommand command)
    {
        thisLogger.LogWarning("Payment webhook event {EventId} refers to unknown payment {PaymentId}.", command.EventId, command.PaymentId);
        return PaymentErrors.PaymentNotFound(command.PaymentId);
    }

    /// <summary>Runs under the room's lock and reads everything it changes after the lock is taken.</summary>
    private async Task<ErrorOr<PaymentWebhookResponse>> ApplyAsync(HandlePaymentWebhookCommand command, CancellationToken cancellationToken)
    {
        //Deliveries of the same event are for the same room, so a parallel one has either finished before this one got the lock or waits for it.
        if(await IsProcessedAsync(command.EventId, cancellationToken))
        {
            return Duplicate(command.EventId);
        }

        PaymentAttemptEntity? attempt = await thisDbContext.PaymentAttempts
            .Include(a => a.Booking).ThenInclude(b => b!.Room)
            .Include(a => a.Booking).ThenInclude(b => b!.User)
            .FirstOrDefaultAsync(a => a.ProviderPaymentId == command.PaymentId, cancellationToken);
        if(attempt?.Booking is not BookingEntity booking)
        {
            return UnknownPayment(command);
        }

        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        PaymentWebhookEventOutcome outcome = command.Type == PaymentWebhookEventTypes.Succeeded
            ? await ApplySuccessAsync(attempt, booking, now, cancellationToken)
            : ApplyFailure(attempt, booking, now);

        await thisDbContext.PaymentWebhookEvents.AddAsync(new PaymentWebhookEventEntity
        {
            ProviderEventId = command.EventId,
            PaymentAttemptId = attempt.Id,
            Type = command.Type,
            Outcome = outcome,
            ReceivedAt = now
        }, cancellationToken);

        try
        {
            await thisDbContext.SaveChangesAsync(cancellationToken);
        }
        catch(DbUpdateConcurrencyException)
        {
            //The attempt was changed outside the room's lock (a resumed pay request saved the provider's id) in between.
            //The error rolls the transaction back; the provider retries and the next delivery sees the new state.
            return PaymentErrors.PaymentConcurrentUpdate(command.PaymentId);
        }
        catch(DbUpdateException exception) when (exception.InnerException is SqlException { Number: SqlUniqueConstraintViolation or SqlUniqueIndexViolation })
        {
            //A second guard: parallel deliveries of the same event already wait for each other on the room's lock. This is an error,
            //not a duplicate, so the transaction is rolled back with whatever part of the batch did run; the provider's next
            //delivery is answered as a duplicate.
            return PaymentErrors.PaymentConcurrentUpdate(command.PaymentId);
        }

        return new PaymentWebhookResponse(
            command.EventId,
            outcome == PaymentWebhookEventOutcome.Applied ? PaymentWebhookOutcome.Applied : PaymentWebhookOutcome.Ignored
        );
    }

    private async ValueTask<PaymentWebhookEventOutcome> ApplySuccessAsync(
        PaymentAttemptEntity attempt,
        BookingEntity booking,
        DateTime now,
        CancellationToken cancellationToken
    )
    {
        if(attempt.Status == PaymentAttemptStatus.Succeeded)
        {
            //A repeated success for the same attempt must not create a second payment or a second confirmation.
            return PaymentWebhookEventOutcome.Ignored;
        }

        attempt.Status = PaymentAttemptStatus.Succeeded;
        attempt.CompletedAt = now;
        attempt.FailureReason = null;

        if(!CanConfirm(booking, now))
        {
            thisLogger.LogWarning(
                "Payment attempt {AttemptId} succeeded, but booking {BookingId} is no longer valid and was not confirmed. A refund is required.",
                attempt.Id, booking.Id
            );
            if(IsHoldExpired(booking, now))
            {
                await QueueSupportEmailAsync(
                    attempt, booking, supportAddress => thisSupportEmailFactory.CreateLatePayment(booking, attempt, now, supportAddress), cancellationToken
                );
            }
            return PaymentWebhookEventOutcome.Applied;
        }

        //A failed payment releases the period, so another booking may have taken it before this attempt succeeded.
        bool isSlotTaken = await thisDbContext.Bookings.AsNoTracking().OccupyingPeriodOf(booking, now).AnyAsync(cancellationToken);
        if(isSlotTaken)
        {
            thisLogger.LogWarning(
                "Payment attempt {AttemptId} succeeded, but the period of booking {BookingId} is taken by another booking. A refund is required.",
                attempt.Id, booking.Id
            );
            await QueueSupportEmailAsync(
                attempt, booking, supportAddress => thisSupportEmailFactory.CreateSlotTakenPayment(booking, attempt, now, supportAddress), cancellationToken
            );
            return PaymentWebhookEventOutcome.Applied;
        }

        //A maintenance window imported after the booking was made closes its period; the import does not touch unpaid bookings.
        bool isUnderMaintenance = await thisDbContext.MaintenanceWindows.AsNoTracking()
            .OverlapsMaintenance(booking.RoomId, booking.StartTime, booking.EndTime)
            .AnyAsync(cancellationToken);
        if(isUnderMaintenance)
        {
            thisLogger.LogWarning(
                "Payment attempt {AttemptId} succeeded, but the period of booking {BookingId} is under maintenance. A refund is required.",
                attempt.Id, booking.Id
            );
            await QueueSupportEmailAsync(
                attempt, booking, supportAddress => thisSupportEmailFactory.CreateMaintenancePayment(booking, attempt, now, supportAddress), cancellationToken
            );
            return PaymentWebhookEventOutcome.Applied;
        }

        booking.PaymentState = BookingPaymentState.PaymentSucceded;
        booking.PaymentTime = now;
        if(booking.User?.Email is string recipient && booking.Room is RoomEntity room)
        {
            await thisDbContext.EmailOutbox.AddAsync(thisEmailFactory.Create(booking, room, recipient), cancellationToken);
        }
        else
        {
            thisLogger.LogWarning("Booking {BookingId} was confirmed, but no confirmation email could be created.", booking.Id);
        }
        return PaymentWebhookEventOutcome.Applied;
    }

    private PaymentWebhookEventOutcome ApplyFailure(PaymentAttemptEntity attempt, BookingEntity booking, DateTime now)
    {
        if(attempt.Status != PaymentAttemptStatus.Pending)
        {
            //A late failure never overrides a success of the same attempt.
            thisLogger.LogInformation("Ignoring failure for payment attempt {AttemptId} in status {Status}.", attempt.Id, attempt.Status);
            return PaymentWebhookEventOutcome.Ignored;
        }

        attempt.Status = PaymentAttemptStatus.Failed;
        attempt.CompletedAt = now;
        attempt.FailureReason = "Declined by the payment provider.";
        if(!booking.Cancelled && booking.PaymentState == BookingPaymentState.PendingPayment)
        {
            booking.PaymentState = BookingPaymentState.PaymentFailed;
        }
        return PaymentWebhookEventOutcome.Applied;
    }

    /// <summary>
    /// Queues the support notification in the same transaction as the webhook event, so a repeated or parallel delivery
    /// of the same event cannot queue a second one.
    /// </summary>
    private async ValueTask QueueSupportEmailAsync(
        PaymentAttemptEntity attempt,
        BookingEntity booking,
        Func<string, EmailOutboxEntity> createEmail,
        CancellationToken cancellationToken
    )
    {
        SupportEmailOptions supportOptions = thisSupportEmailOptions.Value;
        if(!supportOptions.IsConfigured)
        {
            thisLogger.LogWarning(
                "Payment attempt {AttemptId} for booking {BookingId} needs a refund, but no support address is configured ('{Section}:Address').",
                attempt.Id, booking.Id, SupportEmailOptions.SectionName
            );
            return;
        }

        await thisDbContext.EmailOutbox.AddAsync(createEmail(supportOptions.Address!), cancellationToken);
    }

    private static bool CanConfirm(BookingEntity booking, DateTime now)
    {
        return !booking.Cancelled
               && booking.PaymentState is BookingPaymentState.PendingPayment or BookingPaymentState.PaymentFailed
               && !IsHoldExpired(booking, now);
    }

    private static bool IsHoldExpired(BookingEntity booking, DateTime now)
    {
        return booking.PendingPaymentExpireAt <= now;
    }
}
