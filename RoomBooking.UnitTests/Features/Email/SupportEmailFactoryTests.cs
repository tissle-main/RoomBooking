using RoomBooking.Testing;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.UnitTests.Features.Email;

public sealed class SupportEmailFactoryTests
{
    [Test]
    public async ValueTask CreateLatePayment_ShouldContainPaymentLookupDetails()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        SupportEmailFactory factory = new(clock);
        BookingEntity booking = new() { Id = Guid.Parse("0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11") };
        PaymentAttemptEntity attempt = new()
        {
            Id = Guid.Parse("6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b"),
            BookingId = booking.Id,
            ProviderPaymentId = "pay_123"
        };
        DateTime receivedAt = new(2030, 1, 1, 10, 15, 30, 123, DateTimeKind.Utc);

        //Act
        EmailOutboxEntity email = factory.CreateLatePayment(booking, attempt, receivedAt, "support@example.test");

        //Assert
        await Assert.That(email.Recipient).IsEqualTo("support@example.test");
        await Assert.That(email.Subject).IsEqualTo("Запізніла оплата бронювання");
        await Assert.That(email.Body).Contains("закінчився час утримання бронювання");
        await Assert.That(email.Body).Contains("ID бронювання: 0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11");
        await Assert.That(email.Body).Contains("ID спроби оплати: 6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b");
        await Assert.That(email.Body).Contains("ID платежу в провайдера: pay_123");
        await Assert.That(email.Body).Contains("Підтвердження отримано (UTC): 2030-01-01T10:15:30.1230000Z");
        await Assert.That(email.CreatedAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.NextAttemptAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.SentAt).IsNull();
    }

    [Test]
    public async ValueTask CreateSlotTakenPayment_ShouldContainPaymentLookupDetails()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        SupportEmailFactory factory = new(clock);
        BookingEntity booking = new() { Id = Guid.Parse("0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11") };
        PaymentAttemptEntity attempt = new()
        {
            Id = Guid.Parse("6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b"),
            BookingId = booking.Id,
            ProviderPaymentId = "pay_123"
        };
        DateTime receivedAt = new(2030, 1, 1, 10, 15, 30, DateTimeKind.Utc);

        //Act
        EmailOutboxEntity email = factory.CreateSlotTakenPayment(booking, attempt, receivedAt, "support@example.test");

        //Assert
        await Assert.That(email.Recipient).IsEqualTo("support@example.test");
        await Assert.That(email.Subject).IsEqualTo(SupportEmailFactory.SlotTakenPaymentSubject);
        await Assert.That(email.Body).Contains("інше бронювання зайняло ту саму кімнату й період");
        await Assert.That(email.Body).Contains("ID бронювання: 0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11");
        await Assert.That(email.Body).Contains("ID спроби оплати: 6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b");
        await Assert.That(email.Body).Contains("ID платежу в провайдера: pay_123");
        await Assert.That(email.Body).Contains("Підтвердження отримано (UTC): 2030-01-01T10:15:30.0000000Z");
    }

    [Test]
    public async ValueTask CreateMaintenancePayment_ShouldContainPaymentLookupDetails()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        SupportEmailFactory factory = new(clock);
        BookingEntity booking = new() { Id = Guid.Parse("0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11") };
        PaymentAttemptEntity attempt = new()
        {
            Id = Guid.Parse("6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b"),
            BookingId = booking.Id,
            ProviderPaymentId = "pay_123"
        };
        DateTime receivedAt = new(2030, 1, 1, 10, 15, 30, DateTimeKind.Utc);

        //Act
        EmailOutboxEntity email = factory.CreateMaintenancePayment(booking, attempt, receivedAt, "support@example.test");

        //Assert
        await Assert.That(email.Recipient).IsEqualTo("support@example.test");
        await Assert.That(email.Subject).IsEqualTo("Оплата бронювання в період технічних робіт");
        await Assert.That(email.Body).Contains("на цей період у кімнаті заплановано технічні роботи");
        await Assert.That(email.Body).Contains("потрібно повернути кошти");
        await Assert.That(email.Body).Contains("ID бронювання: 0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11");
        await Assert.That(email.Body).Contains("ID спроби оплати: 6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b");
        await Assert.That(email.Body).Contains("ID платежу в провайдера: pay_123");
        await Assert.That(email.Body).Contains("Підтвердження отримано (UTC): 2030-01-01T10:15:30.0000000Z");
        await Assert.That(email.CreatedAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.NextAttemptAt).IsEqualTo(clock.UtcNow());
    }

    [Test]
    public async ValueTask CreateLatePayment_ShouldWriteUtcMarker_WhenKindIsUnspecified()
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        SupportEmailFactory factory = new(clock);
        DateTime receivedAt = new(2030, 1, 1, 10, 15, 30, DateTimeKind.Unspecified);

        //Act
        EmailOutboxEntity email = factory.CreateLatePayment(new BookingEntity(), new PaymentAttemptEntity(), receivedAt, "support@example.test");

        //Assert
        await Assert.That(email.Body).Contains("Підтвердження отримано (UTC): 2030-01-01T10:15:30.0000000Z");
    }
}
