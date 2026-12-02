namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public sealed record class PaymentWebhookResponse(string EventId, PaymentWebhookOutcome Outcome);
