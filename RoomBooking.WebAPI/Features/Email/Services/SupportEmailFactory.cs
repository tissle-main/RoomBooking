using System.Globalization;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class SupportEmailFactory(TimeProvider thisTimeProvider) : ISupportEmailFactory
{
    public const string LatePaymentSubject = "Запізніла оплата бронювання";
    public const string SlotTakenPaymentSubject = "Booking payment for a taken period";

    public EmailOutboxEntity CreateLatePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        return CreateRefundRequest(
            LatePaymentSubject,
            "A booking payment was confirmed after the booking hold expired. The booking was not confirmed; a refund is required.",
            booking, attempt, receivedAtUtc, recipient
        );
    }

    public EmailOutboxEntity CreateSlotTakenPayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        return CreateRefundRequest(
            SlotTakenPaymentSubject,
            "A booking payment was confirmed after another booking took the same room and period. The booking was not confirmed; a refund is required.",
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
                   + $"Booking ID: {booking.Id}{nl}"
                   + $"Payment attempt ID: {attempt.Id}{nl}"
                   + $"Provider payment ID: {attempt.ProviderPaymentId}{nl}"
                   + $"Confirmation received at (UTC): {receivedAt.ToString("O", CultureInfo.InvariantCulture)}",
            CreatedAt = now,
            NextAttemptAt = now
        };
    }
}
