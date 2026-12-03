using ErrorOr;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;

namespace RoomBooking.Testing;

/// <summary>
/// A rate provider with rates against EUR that tests can change between calls (to simulate a moving rate) or make unavailable.
/// The rate of a pair is the cross rate <c>Rates[to] / Rates[from]</c>, like the <c>Fixed</c> provider. It counts calls,
/// so tests can check that a payment already in the target currency does not ask for a rate.
/// </summary>
public sealed class TestExchangeRateProvider : IExchangeRateProvider
{
    public const string SourceName = "Test";
    public static DateOnly RateDate { get; } = new(2026, 12, 1);

    private int thisCalls;

    /// <summary>Units of each currency per 1 EUR: 1 EUR = 1.25 USD = 50 UAH.</summary>
    public Dictionary<string, decimal> Rates { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EUR"] = 1m,
        ["USD"] = 1.25m,
        [TestCommands.Currency] = 50m
    };
    public bool IsUnavailable { get; set; }
    public int Calls => Volatile.Read(ref thisCalls);

    #region IExchangeRateProvider
    public ValueTask<ErrorOr<ExchangeRateQuote>> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref thisCalls);
        ErrorOr<ExchangeRateQuote> result;
        if(IsUnavailable)
        {
            result = ExchangeRateErrors.ProviderUnavailable(from, to, "test provider is down");
        }
        else if(Rates.TryGetValue(from, out decimal fromRate) && Rates.TryGetValue(to, out decimal toRate))
        {
            result = new ExchangeRateQuote(from, to, toRate / fromRate, RateDate, SourceName);
        }
        else
        {
            result = ExchangeRateErrors.UnsupportedCurrency(from, to);
        }
        return ValueTask.FromResult(result);
    }
    #endregion
}
