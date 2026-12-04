namespace RoomBooking.WebAPI.Features.Payment;

public static class PaymentAccounting
{
    /// <summary>
    /// The currency accounting keeps its books in. Every payment attempt stores its amount converted to it (<c>AmountTarget</c>).
    /// The attempt does not store this currency while it is always EUR. Before changing it, in the same release, add a
    /// <c>TargetCurrency</c> column to <c>PaymentAttempts</c> with default value <c>EUR</c> for the existing rows, write it in
    /// <c>CurrencyConversion.ApplyTo</c>, and read it in <c>PayForBookingResponse.From</c>; reports then group <c>AmountTarget</c> by it.
    /// </summary>
    public const string Currency = "EUR";

    /// <summary>The smallest amount a payment may have, in its own currency: a payment of zero pays for nothing.</summary>
    public const decimal MinAmount = 0.01m;
    /// <summary>
    /// The largest amount the database stores (<c>decimal(18,2)</c>), both for the amount in the payment's currency and for the
    /// amount converted to <see cref="Currency"/>.
    /// </summary>
    public const decimal MaxStoredAmount = 9_999_999_999_999_999.99m;
}
