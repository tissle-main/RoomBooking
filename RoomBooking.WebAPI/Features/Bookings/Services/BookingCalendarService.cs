using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Services;

public sealed class BookingCalendarService(TimeProvider thisTimeProvider) : IBookingCalendarService
{
    public string CreateCalendar(BookingEntity booking)
    {
        string roomName = booking.Room?.Name
            ?? throw new InvalidOperationException($"Room for booking '{booking.Id}' must be loaded before creating its calendar.");
        Calendar calendar = new();
        calendar.Events.Add(new CalendarEvent
        {
            Uid = booking.Id.ToString("D"),
            //Ical.Net would read the system clock for DTSTAMP (when the file was created); this keeps one clock for the whole API.
            DtStamp = new CalDateTime(thisTimeProvider.GetUtcNow().UtcDateTime),
            Summary = booking.Title,
            Location = roomName,
            Start = new CalDateTime(booking.StartTime.UtcDateTime),
            End = new CalDateTime(booking.EndTime.UtcDateTime)
        });

        //Ical.Net returns null only for objects it cannot serialize, which a Calendar never is.
        return new CalendarSerializer().SerializeToString(calendar)
            ?? throw new InvalidOperationException($"Ical.Net returned no calendar text for booking '{booking.Id}'.");
    }
}
