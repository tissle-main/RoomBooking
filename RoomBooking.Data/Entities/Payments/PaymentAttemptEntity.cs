using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.Data.Entities.Payments;

public sealed class PaymentAttemptEntity
{
    //Value properties
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid BookingId { get; set; }
    public string? ProviderPaymentId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public PaymentAttemptStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
    public byte[] RowVersion { get; set; } = [];

    //Navigation properties
    public BookingEntity? Booking { get; set; }
    public List<PaymentWebhookEventEntity> WebhookEvents { get; set; } = [];
}
