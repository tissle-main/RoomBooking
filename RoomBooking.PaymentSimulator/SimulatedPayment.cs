namespace RoomBooking.PaymentSimulator;

public sealed class SimulatedPayment
{
    public required string PaymentId { get; init; }
    public required string Reference { get; init; }
    public required decimal Amount { get; init; }
    public required string Currency { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public string Status { get; set; } = "pending";
    public List<SimulatedEvent> Events { get; } = [];
}
