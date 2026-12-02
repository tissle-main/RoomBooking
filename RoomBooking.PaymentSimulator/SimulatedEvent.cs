namespace RoomBooking.PaymentSimulator;

public sealed record class SimulatedEvent(string EventId, string PaymentId, string Type, DateTimeOffset OccurredAt);
