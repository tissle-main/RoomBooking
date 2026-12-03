using System.Globalization;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class BookingEmailFactory(TimeProvider thisTimeProvider) : IBookingEmailFactory
{
    public EmailOutboxEntity Create(BookingEntity booking, RoomEntity room, string recipient)
    {
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        string startTime = booking.StartTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string endTime = booking.EndTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        return new EmailOutboxEntity
        {
            Recipient = recipient,
            Subject = $"Booking confirmed - {booking.Title}",
            Body = $"Your booking has been confirmed.{Environment.NewLine}{Environment.NewLine}"
                   + $"Room: {room.Name}{Environment.NewLine}"
                   + $"Booking period (UTC): {startTime} - {endTime}{Environment.NewLine}"
                   + $"Booking ID: {booking.Id}",
            CreatedAt = now,
            NextAttemptAt = now
        };
    }
}
