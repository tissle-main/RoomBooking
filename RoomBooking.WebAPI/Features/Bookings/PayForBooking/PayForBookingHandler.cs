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
    public async ValueTask<ErrorOr<PayForBookingResponse>> Handle(PayForBookingCommand command, CancellationToken cancellationToken)
    {
        BookingEntity? booking = await thisDbContext.Bookings.FirstOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
        if(booking is null)
        {
            return BookingErrors.BookingNotFound(command.BookingId);
        }
        if(booking.UserId != command.User.Id)
        {
            return BookingErrors.BookingAccessDenied(command.BookingId);
        }
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        //An expired hold no longer reserves the period, so paying for it could double-book the room.
        if(booking.Cancelled
           || booking.PaymentState is not (BookingPaymentState.PendingPayment or BookingPaymentState.PaymentFailed)
           || booking.PendingPaymentExpireAt <= now)
        {
            return BookingErrors.BookingCannotBePaid(command.BookingId);
        }
        //A failed payment releases the period, so another booking may have taken it before this retry.
        bool isSlotTaken = await thisDbContext.Bookings.AsNoTracking().OccupyingPeriodOf(booking, now).AnyAsync(cancellationToken);
        if(isSlotTaken)
        {
            return BookingErrors.BookingSlotTaken(command.BookingId);
        }
        PaymentAttemptEntity? attempt = await FindPendingAttemptAsync(booking.Id, cancellationToken);
        if(attempt is null)
        {
            //The amount in the accounting currency is fixed once, when the attempt is created: a resumed attempt and the webhook keep it,
            //whatever the rate does later. Without a rate nothing is saved and the payment is not sent to the provider.
            ErrorOr<CurrencyConversion> conversion = await thisCurrencyConverter.ConvertAsync(
                command.Price, command.Currency, PaymentAccounting.Currency, cancellationToken
            );
            if(conversion.IsError)
            {
                return conversion.Errors;
            }
            //The attempt is saved before calling the provider so that every provider payment can be traced back to a booking.
            attempt = new PaymentAttemptEntity
            {
                BookingId = booking.Id,
                Status = PaymentAttemptStatus.Pending,
                CreatedAt = now
            };
            conversion.Value.ApplyTo(attempt);
            await thisDbContext.PaymentAttempts.AddAsync(attempt, cancellationToken);
            booking.PaymentState = BookingPaymentState.PendingPayment;
            try
            {
                await thisDbContext.SaveChangesAsync(cancellationToken);
            }
            catch(DbUpdateException exception) when(exception.InnerException is SqlException { Number: SqlUniqueConstraintViolation or SqlUniqueIndexViolation })
            {
                //A parallel request (a double click) saved its attempt first; continue with that one instead of starting a second payment.
                thisDbContext.ChangeTracker.Clear();
                booking = await thisDbContext.Bookings.FirstAsync(b => b.Id == command.BookingId, cancellationToken);
                attempt = await FindPendingAttemptAsync(booking.Id, cancellationToken);
                if(attempt is null)
                {
                    //The parallel attempt has already been rejected by the provider.
                    return PaymentErrors.PaymentInProgress(booking.Id);
                }
            }
        }
        if(attempt.ProviderPaymentId is not null)
        {
            return PaymentErrors.PaymentInProgress(booking.Id);
        }

        //Either a new attempt, or one whose provider call timed out or was interrupted: the provider may already have it,
        //so it is (re)sent with the attempt id as the idempotency key, and the provider answers with the same payment.
        return await InitiatePaymentAsync(booking, attempt, cancellationToken);
    }
    #endregion

    private async ValueTask<ErrorOr<PayForBookingResponse>> InitiatePaymentAsync(
        BookingEntity booking,
        PaymentAttemptEntity attempt,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<PaymentInitiation> initiation = await thisPaymentService.CreatePaymentAsync(attempt.Id, attempt.Amount, attempt.Currency, cancellationToken);
        if(initiation.IsError && initiation.FirstError.Code == PaymentErrors.PaymentProviderTimeoutErrorCode)
        {
            //The outcome is unknown, so the attempt stays pending and the next pay request resumes it.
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
