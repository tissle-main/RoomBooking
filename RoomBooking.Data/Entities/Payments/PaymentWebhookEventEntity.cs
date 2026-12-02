namespace RoomBooking.Data.Entities.Payments;

public sealed class PaymentWebhookEventEntity
{
    //Value properties
    public string ProviderEventId { get; set; } = "";
    public Guid PaymentAttemptId { get; set; }
    public string Type { get; set; } = "";
    public PaymentWebhookEventOutcome Outcome { get; set; }
    public DateTime ReceivedAt { get; set; }

    //Navigation properties
    public PaymentAttemptEntity? PaymentAttempt { get; set; }
}
