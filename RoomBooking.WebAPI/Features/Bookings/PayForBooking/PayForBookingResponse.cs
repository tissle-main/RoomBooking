using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

/// <summary>
/// The payment was handed to the provider; the booking stays pending until the provider's webhook arrives.
/// </summary>
public sealed record class PayForBookingResponse(Guid AttemptId, string ProviderPaymentId, PaymentAttemptStatus Status);
