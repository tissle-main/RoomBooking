using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Bookings.Services;

namespace RoomBooking.UnitTests.Features.Bookings;

public sealed class BookingCalendarServiceTests
{
    private static readonly DateTimeOffset StartTime = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EndTime = new(2030, 1, 1, 11, 30, 0, TimeSpan.Zero);

    [Test]
    public async ValueTask CreateCalendar_ShouldIncludeBookingSummaryAndUtcPeriod()
    {
        //Arrange
        BookingCalendarService service = new();
        Guid bookingId = Guid.Parse("d8e9be53-34e7-45e8-a3ee-5f5e72bd4a37");
        BookingEntity booking = new()
        {
            Id = bookingId,
            Title = "Planning, meeting\r\nSecond line",
            StartTime = StartTime,
            EndTime = EndTime,
            Room = new RoomEntity { Name = "Room, 1\nNorth wing" }
        };

        //Act
        string calendar = service.CreateCalendar(booking);
        string repeatedCalendar = service.CreateCalendar(booking);

        //Assert
        await Assert.That(calendar.Contains("BEGIN:VCALENDAR")).IsTrue();
        await Assert.That(calendar.Contains("BEGIN:VEVENT")).IsTrue();
        await Assert.That(calendar.Contains($"UID:{bookingId:D}")).IsTrue();
        await Assert.That(calendar.Contains("DESCRIPTION:")).IsFalse();
        await Assert.That(calendar.Contains("SUMMARY:Planning\\, meeting\\nSecond line")).IsTrue();
        await Assert.That(calendar.Contains("LOCATION:Room\\, 1\\nNorth wing")).IsTrue();
        await Assert.That(calendar.Contains("DTSTART:20300101T100000Z")).IsTrue();
        await Assert.That(calendar.Contains("DTEND:20300101T113000Z")).IsTrue();
        await Assert.That(calendar).IsEqualTo(repeatedCalendar);
        await Assert.That(calendar.Contains("END:VEVENT")).IsTrue();
        await Assert.That(calendar.Contains("END:VCALENDAR")).IsTrue();
    }
}
