using ErrorOr;
using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.ExchangeRates.Options;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

/// <summary>
/// Rates from <c>ExchangeRates:Fixed</c>, so automated tests do not depend on the network or on today's rate.
/// Rates are given against one base currency; the rate of any other pair is the cross rate <c>rate[to] / rate[from]</c>.
/// </summary>
public sealed class FixedExchangeRateProvider(IOptions<ExchangeRateOptions> thisOptions) : IExchangeRateProvider
{
    public const string SourceName = "Fixed";

    #region IExchangeRateProvider
    public ValueTask<ErrorOr<ExchangeRateQuote>> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        FixedExchangeRateOptions options = thisOptions.Value.Fixed;
        decimal? fromRate = FindRate(options, from);
        decimal? toRate = FindRate(options, to);
        ErrorOr<ExchangeRateQuote> result = fromRate is > 0m && toRate is > 0m
            ? new ExchangeRateQuote(from, to, toRate.Value / fromRate.Value, options.RateDate, SourceName)
            : ExchangeRateErrors.UnsupportedCurrency(from, to);
        return ValueTask.FromResult(result);
    }
    #endregion

    /// <summary>Units of <paramref name="currency"/> per 1 unit of the base currency; null when the currency is not configured.</summary>
    private static decimal? FindRate(FixedExchangeRateOptions options, string currency)
    {
        if(string.Equals(currency, options.BaseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return 1m;
        }
        //Configuration binding may replace the dictionary and its comparer, so the lookup ignores case itself.
        foreach((string code, decimal rate) in options.Rates)
        {
            if(string.Equals(code, currency, StringComparison.OrdinalIgnoreCase))
            {
                return rate;
            }
        }
        return null;
    }
}
