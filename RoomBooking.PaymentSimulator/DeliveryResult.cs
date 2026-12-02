namespace RoomBooking.PaymentSimulator;

/// <summary>What happened when an event was posted to the Room Booking webhook.</summary>
public sealed record class DeliveryResult(
    string EventId,
    string Type,
    string PaymentId,
    bool SignatureValid,
    int? WebhookStatusCode,
    string WebhookResponse
);
