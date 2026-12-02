namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public enum PaymentWebhookOutcome
{
    /// <summary>The event changed the payment attempt.</summary>
    Applied,
    /// <summary>The event was recorded but changed nothing, e.g. a late failure after success.</summary>
    Ignored,
    /// <summary>The event id was already processed.</summary>
    Duplicate
}
