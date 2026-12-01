using ErrorOr;
using Mediator;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Bookings.Services;

namespace RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;

public sealed class DownloadBookingCalendarHandler(
    AppDbContext thisDbContext,
    IBookingCalendarService thisBookingCalendarService
) : ICommandHandler<DownloadBookingCalendarCommand, ErrorOr<string>>
{
    #region ICommandHandler<DownloadBookingCalendarCommand, ErrorOr<string>>
    public async ValueTask<ErrorOr<string>> Handle(DownloadBookingCalendarCommand command, CancellationToken cancellationToken)
    {
        BookingEntity? booking = await thisDbContext.Bookings.AsNoTracking()
            .Include(b => b.Room)
            .FirstOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
        if(booking is null)
        {
            return BookingErrors.BookingNotFound(command.BookingId);
        }
        if(booking.UserId != command.User.Id)
        {
            return BookingErrors.BookingAccessDenied(command.BookingId);
        }
        if(booking.Cancelled || booking.PaymentState is not (BookingPaymentState.NotRequired or BookingPaymentState.PaymentSucceded))
        {
            return BookingErrors.BookingCannotBeDownloaded(command.BookingId);
        }

        return thisBookingCalendarService.CreateCalendar(booking);
    }
    #endregion
}
