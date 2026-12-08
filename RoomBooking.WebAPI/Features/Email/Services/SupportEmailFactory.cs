using System.Globalization;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class SupportEmailFactory(TimeProvider thisTimeProvider) : ISupportEmailFactory
{
    public const string LatePaymentSubject = "Запізніла оплата бронювання";
    public const string SlotTakenPaymentSubject = "Оплата бронювання за зайнятий період";
    public const string MaintenancePaymentSubject = "Оплата бронювання в період технічних робіт";

    public EmailOutboxEntity CreateLatePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        return CreateRefundRequest(
            LatePaymentSubject,
            "Оплату бронювання підтверджено після того, як закінчився час утримання бронювання. Бронювання не підтверджено; потрібно повернути кошти.",
            booking, attempt, receivedAtUtc, recipient
        );
    }

    public EmailOutboxEntity CreateSlotTakenPayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        return CreateRefundRequest(
            SlotTakenPaymentSubject,
            "Оплату бронювання підтверджено після того, як інше бронювання зайняло ту саму кімнату й період. Бронювання не підтверджено; потрібно повернути кошти.",
            booking, attempt, receivedAtUtc, recipient
        );
    }

    public EmailOutboxEntity CreateMaintenancePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        return CreateRefundRequest(
            MaintenancePaymentSubject,
            "Оплату бронювання підтверджено, але на цей період у кімнаті заплановано технічні роботи. Бронювання не підтверджено; потрібно повернути кошти.",
            booking, attempt, receivedAtUtc, recipient
        );
    }

    private EmailOutboxEntity CreateRefundRequest(
        string subject,
        string summary,
        BookingEntity booking,
        PaymentAttemptEntity attempt,
        DateTime receivedAtUtc,
        string recipient
    )
    {
        DateTime receivedAt = DateTime.SpecifyKind(receivedAtUtc, DateTimeKind.Utc);
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        string nl = Environment.NewLine;
        return new EmailOutboxEntity
        {
            Recipient = recipient,
            Subject = subject,
            Body = $"{summary}{nl}{nl}"
                   + $"ID бронювання: {booking.Id}{nl}"
                   + $"ID спроби оплати: {attempt.Id}{nl}"
                   + $"ID платежу в провайдера: {attempt.ProviderPaymentId}{nl}"
                   + $"Підтвердження отримано (UTC): {receivedAt.ToString("O", CultureInfo.InvariantCulture)}",
            CreatedAt = now,
            NextAttemptAt = now
        };
    }
}
