namespace RoomBooking.WebAPI.Features.Payment.Services;

public static class PaymentWebhookHeaders
{
    public const string Timestamp = "X-Webhook-Timestamp";
    public const string Signature = "X-Webhook-Signature";
    public const string SignaturePrefix = "sha256=";
}
