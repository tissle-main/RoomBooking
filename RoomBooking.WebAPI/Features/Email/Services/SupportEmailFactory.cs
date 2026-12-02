using System.Globalization;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class SupportEmailFactory(TimeProvider thisTimeProvider) : ISupportEmailFactory
{
    public const string LatePaymentSubject = "Late booking payment";

    public EmailOutboxEntity CreateLatePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient)
    {
        DateTime receivedAt = DateTime.SpecifyKind(receivedAtUtc, DateTimeKind.Utc);
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        string nl = Environment.NewLine;
        return new EmailOutboxEntity
        {
            Recipient = recipient,
            Subject = LatePaymentSubject,
            Body = $"A booking payment was confirmed after the booking hold expired. The booking was not confirmed; a refund is required.{nl}{nl}"
                   + $"Booking ID: {booking.Id}{nl}"
                   + $"Payment attempt ID: {attempt.Id}{nl}"
                   + $"Provider payment ID: {attempt.ProviderPaymentId}{nl}"
                   + $"Confirmation received at (UTC): {receivedAt.ToString("O", CultureInfo.InvariantCulture)}",
            CreatedAt = now,
            NextAttemptAt = now
        };
    }
}
