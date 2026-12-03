using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Features.Payment;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

/// <summary>
/// The payment was handed to the provider; the booking stays pending until the provider's webhook arrives.
/// The provider charges <see cref="Amount"/> in <see cref="Currency"/>; <see cref="AmountTarget"/> is the accounting amount in
/// <see cref="TargetCurrency"/>, fixed at <see cref="ExchangeRate"/> (units of <see cref="TargetCurrency"/> per 1 <see cref="Currency"/>)
/// when the attempt was created.
/// </summary>
public sealed record class PayForBookingResponse(
    Guid AttemptId,
    string ProviderPaymentId,
    PaymentAttemptStatus Status,
    decimal Amount,
    string Currency,
    decimal AmountTarget,
    string TargetCurrency,
    decimal ExchangeRate,
    DateOnly ExchangeRateDate
)
{
    public static PayForBookingResponse From(PaymentAttemptEntity attempt)
    {
        return new PayForBookingResponse(
            attempt.Id,
            attempt.ProviderPaymentId!,
            attempt.Status,
            attempt.Amount,
            attempt.Currency,
            attempt.AmountTarget,
            PaymentAccounting.Currency,
            attempt.ExchangeRate,
            attempt.ExchangeRateDate
        );
    }
}
