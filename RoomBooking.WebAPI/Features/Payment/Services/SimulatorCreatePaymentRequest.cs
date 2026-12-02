namespace RoomBooking.WebAPI.Features.Payment.Services;

/// <summary>Body of the simulator's create-payment call.</summary>
internal sealed record class SimulatorCreatePaymentRequest(string Reference, decimal Amount, string Currency);
