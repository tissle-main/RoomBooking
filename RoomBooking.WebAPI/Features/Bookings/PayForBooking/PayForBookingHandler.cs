using ErrorOr;
using Mediator;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.Payment.Services;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingHandler(
    AppDbContext thisDbContext,
    IPaymentService thisPaymentService,
    TimeProvider thisTimeProvider
) : ICommandHandler<PayForBookingCommand, ErrorOr<PayForBookingResponse>>
{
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
        bool hasPendingAttempt = await thisDbContext.PaymentAttempts.AnyAsync(
            a => a.BookingId == booking.Id && a.Status == PaymentAttemptStatus.Pending,
            cancellationToken
        );
        if(hasPendingAttempt)
        {
            return PaymentErrors.PaymentInProgress(booking.Id);
        }

        //The attempt is saved before calling the provider so that every provider payment can be traced back to a booking.
        PaymentAttemptEntity attempt = new()
        {
            BookingId = booking.Id,
            Amount = command.Price,
            Currency = command.Currency,
            Status = PaymentAttemptStatus.Pending,
            CreatedAt = now
        };
        await thisDbContext.PaymentAttempts.AddAsync(attempt, cancellationToken);
        booking.PaymentState = BookingPaymentState.PendingPayment;
        await thisDbContext.SaveChangesAsync(cancellationToken);

        ErrorOr<PaymentInitiation> initiation = await thisPaymentService.CreatePaymentAsync(attempt.Id, attempt.Amount, attempt.Currency, cancellationToken);
        if(initiation.IsError)
        {
            attempt.Status = PaymentAttemptStatus.Failed;
            attempt.CompletedAt = thisTimeProvider.GetUtcNow().UtcDateTime;
            attempt.FailureReason = initiation.FirstError.Description;
            booking.PaymentState = BookingPaymentState.PaymentFailed;
            await thisDbContext.SaveChangesAsync(CancellationToken.None);
            return initiation.Errors;
        }

        attempt.ProviderPaymentId = initiation.Value.ProviderPaymentId;
        await thisDbContext.SaveChangesAsync(CancellationToken.None);
        return new PayForBookingResponse(attempt.Id, attempt.ProviderPaymentId, attempt.Status);
    }
    #endregion
}
