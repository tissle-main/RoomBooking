using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Email.Services;

public interface IBookingEmailFactory
{
    EmailOutboxEntity Create(BookingEntity booking, RoomEntity room, string recipient);
}
