using RoomBooking.Testing;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.UnitTests.Features.Email;

public sealed class BookingEmailFactoryTests
{
    private const string Recipient = "user@example.test";
    private static readonly Guid BookingId = Guid.Parse("5b2c8a17-3f1e-4d6a-9c0b-7e8f9a0b1c2d");

    private static BookingEntity CreateBooking(DateTimeOffset start, DateTimeOffset end)
    {
        return new BookingEntity { Id = BookingId, Title = "Planning", StartTime = start, EndTime = end };
    }

    [Test]
    public async ValueTask Create_ShouldQueueConfirmationWithBookingDetails()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        BookingEmailFactory factory = new(clock);
        BookingEntity booking = CreateBooking(TestBookings.DefaultStart, TestBookings.DefaultEnd);

        //Act
        EmailOutboxEntity email = factory.Create(booking, new RoomEntity { Name = "Room 1" }, Recipient);

        //Assert
        await Assert.That(email.Recipient).IsEqualTo(Recipient);
        await Assert.That(email.Subject).IsEqualTo("Бронювання підтверджено - Planning");
        await Assert.That(email.Body).Contains("Кімната: Room 1");
        await Assert.That(email.Body).Contains("Період бронювання (UTC): 2030-01-01T10:00:00.0000000Z - 2030-01-01T11:00:00.0000000Z");
        await Assert.That(email.Body).Contains($"ID бронювання: {BookingId}");
        await Assert.That(email.CreatedAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.NextAttemptAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.SentAt).IsNull();
        await Assert.That(email.Attempts).IsEqualTo(0);
    }

    [Test]
    [Arguments("Planning\r\nmeeting")]
    [Arguments("Planning\nmeeting")]
    [Arguments("Planning\rmeeting")]
    public async ValueTask Create_ShouldReplaceLineBreaksInSubjectWithSpaces(string title)
    {
        //Arrange
        BookingEmailFactory factory = new(TestClock.Create());
        BookingEntity booking = CreateBooking(TestBookings.DefaultStart, TestBookings.DefaultEnd);
        booking.Title = title;

        //Act
        EmailOutboxEntity email = factory.Create(booking, new RoomEntity { Name = "Room 1" }, Recipient);

        //Assert
        await Assert.That(email.Subject).IsEqualTo("Бронювання підтверджено - Planning meeting");
    }

    [Test]
    public async ValueTask Create_ShouldReplaceEachLineBreakWithOneSpace()
    {
        //Arrange
        BookingEmailFactory factory = new(TestClock.Create());
        BookingEntity booking = CreateBooking(TestBookings.DefaultStart, TestBookings.DefaultEnd);
        booking.Title = "A\r\n\r\nB\n";

        //Act
        EmailOutboxEntity email = factory.Create(booking, new RoomEntity { Name = "Room 1" }, Recipient);

        //Assert
        await Assert.That(email.Subject).IsEqualTo("Бронювання підтверджено - A  B ");
    }

    [Test]
    public async ValueTask Create_ShouldWriteBookingPeriodInUtc_WhenBookingHasAnotherOffset()
    {
        //Arrange
        BookingEmailFactory factory = new(TestClock.Create());
        TimeSpan kyiv = TimeSpan.FromHours(2);
        BookingEntity booking = CreateBooking(new DateTimeOffset(2030, 1, 1, 12, 0, 0, kyiv), new DateTimeOffset(2030, 1, 1, 13, 0, 0, kyiv));

        //Act
        EmailOutboxEntity email = factory.Create(booking, new RoomEntity { Name = "Room 1" }, Recipient);

        //Assert
        await Assert.That(email.Body).Contains("Період бронювання (UTC): 2030-01-01T10:00:00.0000000Z - 2030-01-01T11:00:00.0000000Z");
    }
}
