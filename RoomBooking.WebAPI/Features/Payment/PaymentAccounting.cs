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
}
