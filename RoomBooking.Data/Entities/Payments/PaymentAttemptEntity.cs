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
    //Conversion to the accounting currency (EUR), fixed when the attempt is created: AmountTarget = Round(Amount * ExchangeRate, 2),
    //where ExchangeRate is the number of EUR per 1 unit of Currency (1 for a payment in EUR).
    //Every attempt created since the conversion was introduced has all four. They are all null only for an older attempt in another
    //currency than EUR, whose rate was never stored: its amount in EUR is unknown (see migration FillLegacyPaymentConversion).
    public decimal? AmountTarget { get; set; }
    public decimal? ExchangeRate { get; set; }
    public DateOnly? ExchangeRateDate { get; set; }
    public string? ExchangeRateSource { get; set; }
    public PaymentAttemptStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
    public byte[] RowVersion { get; set; } = [];

    //Navigation properties
    public BookingEntity? Booking { get; set; }
    public List<PaymentWebhookEventEntity> WebhookEvents { get; set; } = [];
}
