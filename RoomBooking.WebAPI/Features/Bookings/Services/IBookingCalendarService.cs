using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Services;

public interface IBookingCalendarService
{
    string CreateCalendar(BookingEntity booking);
}
