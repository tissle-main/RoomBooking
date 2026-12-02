namespace RoomBooking.WebAPI.Features.Payment.Webhook;

/// <summary>
/// Payload the payment provider posts to the webhook.
/// </summary>
public sealed record class PaymentWebhookEvent(string EventId, string PaymentId, string Type, DateTimeOffset OccurredAt);
