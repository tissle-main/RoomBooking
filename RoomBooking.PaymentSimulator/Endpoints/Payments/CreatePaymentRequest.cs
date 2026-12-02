namespace RoomBooking.PaymentSimulator.Endpoints.Payments;

public sealed record class CreatePaymentRequest(string Reference, decimal Amount, string Currency);
