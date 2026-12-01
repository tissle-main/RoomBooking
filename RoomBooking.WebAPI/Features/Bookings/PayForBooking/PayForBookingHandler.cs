using ErrorOr;
using Mediator;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Payment.Pay;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingHandler(AppDbContext thisDbContext, IMediator thisMediator, IBookingEmailFactory emailFactory) : ICommandHandler<PayForBookingCommand, ErrorOr<Unit>>
{
    #region ICommandHandler<PayForBookingCommand, ErrorOr<Unit>>
    public async ValueTask<ErrorOr<Unit>> Handle(PayForBookingCommand command, CancellationToken cancellationToken)
    {
        BookingEntity? booking = await thisDbContext.Bookings
            .Include(item => item.Room)
            .Include(item => item.User)
            .FirstOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
        if(booking is null)
        {
            return BookingErrors.BookingNotFound(command.BookingId);
        }
        if(booking.UserId != command.User.Id)
        {
            return BookingErrors.BookingAccessDenied(command.BookingId);
        }
        if(booking.Cancelled
           || booking.PaymentState is not (BookingPaymentState.PendingPayment or BookingPaymentState.PaymentFailed))
        {
            return BookingErrors.BookingCannotBePaid(command.BookingId);
        }

        if(booking.User?.Email is not string recipient)
        {
            return BookingErrors.BookingUserEmailMissing(booking.UserId);
        }
        if(booking.Room is not RoomEntity room)
        {
            return BookingErrors.BookingRoomMissing(booking.RoomId, booking.Id);
        }

        ErrorOr<Unit> paymentResult = await thisMediator.Send(new PayCommand(command.Price, command.Currency), cancellationToken);
        booking.PaymentState = paymentResult.IsError ? BookingPaymentState.PaymentFailed : BookingPaymentState.PaymentSucceded;
        if(!paymentResult.IsError)
        {
            await thisDbContext.EmailOutbox.AddAsync(emailFactory.Create(booking, room, recipient), cancellationToken);
        }
        await thisDbContext.SaveChangesAsync(cancellationToken);
        return paymentResult;
    }
    #endregion
}
