namespace RoomBooking.WebAPI.Features.Payment.Services;

/// <summary>Answer of the simulator's create-payment call.</summary>
internal sealed record class SimulatorCreatePaymentResponse(string PaymentId);
