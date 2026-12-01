using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Services;

public sealed class BookingCalendarService : IBookingCalendarService
{
    public string CreateCalendar(BookingEntity booking)
    {
        string roomName = booking.Room?.Name
            ?? throw new InvalidOperationException($"Room for booking '{booking.Id}' must be loaded before creating its calendar.");
        Calendar calendar = new();
        calendar.Events.Add(new CalendarEvent
        {
            Uid = booking.Id.ToString("D"),
            Summary = booking.Title,
            Location = roomName,
            Start = new CalDateTime(booking.StartTime.UtcDateTime),
            End = new CalDateTime(booking.EndTime.UtcDateTime)
        });

        return new CalendarSerializer().SerializeToString(calendar);
    }
}
