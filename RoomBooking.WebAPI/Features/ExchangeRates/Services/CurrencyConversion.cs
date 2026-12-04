using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

/// <summary>
/// The conversion of <paramref name="Amount"/> in <paramref name="Currency"/> to <paramref name="TargetCurrency"/>, with everything
/// needed to repeat it later: <c>AmountTarget = <see cref="Calculate"/>(Amount, Rate)</c>, where <c>Rate</c> is the number of units of
/// <c>TargetCurrency</c> per 1 <c>Currency</c> (1 when both are the same).
/// </summary>
public sealed record class CurrencyConversion(
    decimal Amount,
    string Currency,
    string TargetCurrency,
    decimal Rate,
    DateOnly RateDate,
    string Source,
    decimal AmountTarget
)
{
    /// <summary>The source of the 1:1 rate when the amount is already in the target currency.</summary>
    public const string IdentitySource = "Identity";
    public const int AmountDecimals = 2;
    /// <summary>Rates are rounded to the stored scale before use, so the stored rate repeats the stored result exactly.</summary>
    public const int RateDecimals = PaymentEntityConstraints.ExchangeRateScale;

    /// <summary>The single conversion formula. Rounds half away from zero to cents.</summary>
    public static decimal Calculate(decimal amount, decimal rate)
    {
        return Math.Round(amount * rate, AmountDecimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>Repeats the calculation from the values stored on the attempt; <c>null</c> for an older attempt whose rate is unknown.</summary>
    public static decimal? Recalculate(PaymentAttemptEntity attempt)
    {
        return attempt.ExchangeRate is decimal rate ? Calculate(attempt.Amount, rate) : null;
    }

    public void ApplyTo(PaymentAttemptEntity attempt)
    {
        attempt.Amount = Amount;
        attempt.Currency = Currency;
        attempt.AmountTarget = AmountTarget;
        attempt.ExchangeRate = Rate;
        attempt.ExchangeRateDate = RateDate;
        attempt.ExchangeRateSource = Source;
    }
}
