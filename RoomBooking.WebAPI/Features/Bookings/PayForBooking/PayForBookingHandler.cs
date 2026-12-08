using ErrorOr;
using Mediator;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.Payment.Services;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingHandler(
    AppDbContext thisDbContext,
    IPaymentService thisPaymentService,
    ICurrencyConverter thisCurrencyConverter,
    TimeProvider thisTimeProvider
) : ICommandHandler<PayForBookingCommand, ErrorOr<PayForBookingResponse>>
{
    private const int SqlUniqueConstraintViolation = 2627;
    private const int SqlUniqueIndexViolation = 2601;

    #region ICommandHandler<PayForBookingCommand, ErrorOr<PayForBookingResponse>>
    /// <summary>
    /// Checks and takes the booking's period under the room's lock (<see cref="RoomLock"/>), the same lock creating a booking and a
    /// successful webhook take, then calls the provider after the lock is released. The exchange rate is fetched before the lock:
    /// neither remote call may keep the room locked for other requests.
    /// </summary>
    public async ValueTask<ErrorOr<PayForBookingResponse>> Handle(PayForBookingCommand command, CancellationToken cancellationToken)
    {
        BookingEntity? booking = await thisDbContext.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
        if(booking is null)
        {
            return BookingErrors.BookingNotFound(command.BookingId);
        }
        if(booking.UserId != command.User.Id)
        {
            return BookingErrors.BookingAccessDenied(command.BookingId);
        }
        //A quick answer without the lock and the rate; the state is checked again under the lock.
        if(!CanBePaid(booking, thisTimeProvider.GetUtcNow().UtcDateTime))
        {
            return BookingErrors.BookingCannotBePaid(command.BookingId);
        }

        CurrencyConversion? conversion = null;
        bool hasPendingAttempt = await thisDbContext.PaymentAttempts.AsNoTracking()
            .AnyAsync(a => a.BookingId == booking.Id && a.Status == PaymentAttemptStatus.Pending, cancellationToken);
        if(!hasPendingAttempt)
        {
            //The amount in the accounting currency is fixed once, when the attempt is created: a resumed attempt and the webhook keep it,
            //whatever the rate does later. Without a rate nothing is saved and the payment is not sent to the provider.
            ErrorOr<CurrencyConversion> converted = await thisCurrencyConverter.ConvertAsync(
                command.Price, command.Currency, PaymentAccounting.Currency, cancellationToken
            );
            if(converted.IsError)
            {
                return converted.Errors;
            }
            //A rate above 1 can make a storable price too large to store in the accounting currency; nothing is saved or sent then.
            if(converted.Value.AmountTarget > PaymentAccounting.MaxStoredAmount)
            {
                return PaymentErrors.PaymentAmountOutOfRange(converted.Value.AmountTarget, PaymentAccounting.Currency);
            }
            conversion = converted.Value;
        }

        ErrorOr<PaymentAttemptEntity> reserved = await thisDbContext.ExecuteUnderRoomLockAsync(
            booking.RoomId,
            (_, attemptCancellationToken) => ReserveAsync(command.BookingId, conversion, attemptCancellationToken),
            cancellationToken
        );
        if(reserved.IsError)
        {
            return reserved.Errors;
        }
        PaymentAttemptEntity attempt = reserved.Value;
        if(attempt.ProviderPaymentId is not null)
        {
            return PaymentErrors.PaymentInProgress(booking.Id);
        }

        //Either a new attempt, or one whose provider call timed out or was interrupted: the provider may already have it,
        //so it is (re)sent with the attempt id as the idempotency key, and the provider answers with the same payment.
        //ReserveAsync left the booking and the attempt tracked, so this finds the booking without a query.
        BookingEntity trackedBooking = await thisDbContext.Bookings.FindAsync([command.BookingId], cancellationToken)
            ?? throw new InvalidOperationException($"Booking {command.BookingId} is not tracked after its payment attempt was reserved.");
        return await InitiatePaymentAsync(trackedBooking, attempt, cancellationToken);
    }
    #endregion

    /// <summary>
    /// Runs under the room's lock. Checks the booking, its period and the room's maintenance windows again and either takes the pending attempt (a parallel request
    /// or an interrupted provider call created it) or saves a new one, which puts the booking back to <c>PendingPayment</c> and so
    /// takes its period again.
    /// </summary>
    private async Task<ErrorOr<PaymentAttemptEntity>> ReserveAsync(Guid bookingId, CurrencyConversion? conversion, CancellationToken cancellationToken)
    {
        BookingEntity? booking = await thisDbContext.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);
        if(booking is null)
        {
            return BookingErrors.BookingNotFound(bookingId);
        }
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        if(!CanBePaid(booking, now))
        {
            return BookingErrors.BookingCannotBePaid(bookingId);
        }
        //A failed payment releases the period, so another booking may have taken it before this retry.
        bool isSlotTaken = await thisDbContext.Bookings.AsNoTracking().OccupyingPeriodOf(booking, now).AnyAsync(cancellationToken);
        if(isSlotTaken)
        {
            return BookingErrors.BookingSlotTaken(bookingId);
        }
        //A maintenance window imported after the booking was made closes its period: it cannot be paid, now or on a retry.
        bool isUnderMaintenance = await thisDbContext.MaintenanceWindows.AsNoTracking()
            .OverlapsMaintenance(booking.RoomId, booking.StartTime, booking.EndTime)
            .AnyAsync(cancellationToken);
        if(isUnderMaintenance)
        {
            return BookingErrors.BookingRoomUnderMaintenance(booking.RoomId);
        }

        PaymentAttemptEntity? attempt = await FindPendingAttemptAsync(booking.Id, cancellationToken);
        if(attempt is not null)
        {
            return attempt;
        }
        if(conversion is null)
        {
            //There was a pending attempt before the lock, and the provider has rejected it since.
            return PaymentErrors.PaymentInProgress(booking.Id);
        }

        //The attempt is saved before calling the provider so that every provider payment can be traced back to a booking.
        attempt = new PaymentAttemptEntity
        {
            BookingId = booking.Id,
            Status = PaymentAttemptStatus.Pending,
            CreatedAt = now
        };
        conversion.ApplyTo(attempt);
        await thisDbContext.PaymentAttempts.AddAsync(attempt, cancellationToken);
        booking.PaymentState = BookingPaymentState.PendingPayment;
        try
        {
            await thisDbContext.SaveChangesAsync(cancellationToken);
        }
        catch(DbUpdateException exception) when(exception.InnerException is SqlException { Number: SqlUniqueConstraintViolation or SqlUniqueIndexViolation })
        {
            //The unique index on the pending attempt is a second guard: requests for the same booking already wait for each other on
            //the room's lock, so the one that waited finds the attempt above. Nothing of this request is committed.
            return PaymentErrors.PaymentInProgress(booking.Id);
        }
        return attempt;
    }

    /// <summary>An expired hold no longer reserves the period, so paying for it could double-book the room.</summary>
    private static bool CanBePaid(BookingEntity booking, DateTime now)
    {
        return !booking.Cancelled
               && booking.PaymentState is BookingPaymentState.PendingPayment or BookingPaymentState.PaymentFailed
               && booking.PendingPaymentExpireAt > now;
    }

    private async ValueTask<ErrorOr<PayForBookingResponse>> InitiatePaymentAsync(
        BookingEntity booking,
        PaymentAttemptEntity attempt,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<PaymentInitiation> initiation = await thisPaymentService.CreatePaymentAsync(attempt.Id, attempt.Amount, attempt.Currency, cancellationToken);
        if(initiation.IsError && PaymentErrors.IsProviderResultUnknown(initiation.FirstError))
        {
            //A timeout, a broken connection or a server error: the provider may have the payment. The attempt stays pending
            //and the next pay request resumes it with the same idempotency key instead of starting a second payment.
            return initiation.Errors;
        }

        if(initiation.IsError)
        {
            attempt.Status = PaymentAttemptStatus.Failed;
            attempt.CompletedAt = thisTimeProvider.GetUtcNow().UtcDateTime;
            attempt.FailureReason = initiation.FirstError.Description;
            booking.PaymentState = BookingPaymentState.PaymentFailed;
        }
        else
        {
            attempt.ProviderPaymentId = initiation.Value.ProviderPaymentId;
        }

        try
        {
            await thisDbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch(DbUpdateConcurrencyException)
        {
            //A parallel request resumed the same attempt and saved its result first.
            thisDbContext.ChangeTracker.Clear();
            PaymentAttemptEntity? saved = await thisDbContext.PaymentAttempts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == attempt.Id, CancellationToken.None);
            if(saved?.ProviderPaymentId is not null && !initiation.IsError && saved.ProviderPaymentId == initiation.Value.ProviderPaymentId)
            {
                return PayForBookingResponse.From(saved);
            }
            return initiation.IsError ? initiation.Errors : PaymentErrors.PaymentInProgress(booking.Id);
        }

        return initiation.IsError
            ? initiation.Errors
            : PayForBookingResponse.From(attempt);
    }

    private async ValueTask<PaymentAttemptEntity?> FindPendingAttemptAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        return await thisDbContext.PaymentAttempts.FirstOrDefaultAsync(
            a => a.BookingId == bookingId && a.Status == PaymentAttemptStatus.Pending,
            cancellationToken
        );
    }
}
