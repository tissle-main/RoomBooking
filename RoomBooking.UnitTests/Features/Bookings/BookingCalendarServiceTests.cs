using RoomBooking.Testing;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Features.Bookings.Services;

namespace RoomBooking.UnitTests.Features.Bookings;

public sealed class BookingCalendarServiceTests
{
    private static readonly DateTimeOffset StartTime = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EndTime = new(2030, 1, 1, 11, 30, 0, TimeSpan.Zero);
    private static readonly Guid BookingId = Guid.Parse("d8e9be53-34e7-45e8-a3ee-5f5e72bd4a37");

    private static BookingEntity CreateBooking()
    {
        return new BookingEntity
        {
            Id = BookingId,
            Title = "Planning, meeting\r\nSecond line",
            StartTime = StartTime,
            EndTime = EndTime,
            Room = new RoomEntity { Name = "Room, 1\nNorth wing" }
        };
    }

    [Test]
    public async ValueTask CreateCalendar_ShouldIncludeBookingSummaryAndUtcPeriod()
    {
        //Arrange
        BookingCalendarService service = new(TestClock.Create());

        //Act
        string calendar = service.CreateCalendar(CreateBooking());

        //Assert
        await Assert.That(calendar).Contains("BEGIN:VCALENDAR");
        await Assert.That(calendar).Contains("BEGIN:VEVENT");
        await Assert.That(calendar).Contains($"UID:{BookingId:D}");
        await Assert.That(calendar).DoesNotContain("DESCRIPTION:");
        await Assert.That(calendar).Contains("SUMMARY:Planning\\, meeting\\nSecond line");
        await Assert.That(calendar).Contains("LOCATION:Room\\, 1\\nNorth wing");
        await Assert.That(calendar).Contains("DTSTART:20300101T100000Z");
        await Assert.That(calendar).Contains("DTEND:20300101T113000Z");
        await Assert.That(calendar).Contains("END:VEVENT");
        await Assert.That(calendar).Contains("END:VCALENDAR");
    }

    [Test]
    public async ValueTask CreateCalendar_ShouldWritePeriodInUtc_WhenBookingHasAnotherOffset()
    {
        //Arrange
        BookingCalendarService service = new(TestClock.Create());
        TimeSpan kyiv = TimeSpan.FromHours(2);
        BookingEntity booking = CreateBooking();
        booking.StartTime = new DateTimeOffset(2030, 1, 1, 12, 0, 0, kyiv);
        booking.EndTime = new DateTimeOffset(2030, 1, 1, 13, 30, 0, kyiv);

        //Act
        string calendar = service.CreateCalendar(booking);

        //Assert
        await Assert.That(calendar).Contains("DTSTART:20300101T100000Z");
        await Assert.That(calendar).Contains("DTEND:20300101T113000Z");
    }

    [Test]
    public async ValueTask CreateCalendar_ShouldStampCalendarWithCurrentTime()
    {
        //Arrange
        BookingCalendarService service = new(TestClock.Create());

        //Act
        string calendar = service.CreateCalendar(CreateBooking());

        //Assert
        await Assert.That(calendar).Contains("DTSTAMP:20300101T090000Z");
    }

    /// <summary>
    /// The calendar carries the time it was created (DTSTAMP), so two calls give the same file only at the same moment.
    /// The fake clock stands still here; before, the test compared two calls on the system clock and failed whenever
    /// they fell into different seconds.
    /// </summary>
    [Test]
    public async ValueTask CreateCalendar_ShouldReturnSameCalendar_ForSameBookingAtSameTime()
    {
        //Arrange
        BookingCalendarService service = new(TestClock.Create());

        //Act
        string calendar = service.CreateCalendar(CreateBooking());
        string repeatedCalendar = service.CreateCalendar(CreateBooking());

        //Assert
        await Assert.That(repeatedCalendar).IsEqualTo(calendar);
    }

    [Test]
    public async ValueTask CreateCalendar_ShouldKeepUid_WhenCreatedAgainLater()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        BookingCalendarService service = new(clock);
        string calendar = service.CreateCalendar(CreateBooking());
        clock.Advance(TimeSpan.FromMinutes(5));

        //Act
        string laterCalendar = service.CreateCalendar(CreateBooking());

        //Assert
        await Assert.That(laterCalendar).Contains($"UID:{BookingId:D}");
        await Assert.That(laterCalendar).Contains("DTSTAMP:20300101T090500Z");
        await Assert.That(laterCalendar).IsNotEqualTo(calendar);
    }
}
