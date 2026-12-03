using ErrorOr;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

public sealed class CurrencyConverter(IExchangeRateProvider thisRateProvider, TimeProvider thisTimeProvider) : ICurrencyConverter
{
    #region ICurrencyConverter
    public async ValueTask<ErrorOr<CurrencyConversion>> ConvertAsync(decimal amount, string from, string to, CancellationToken cancellationToken)
    {
        if(string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            DateOnly today = DateOnly.FromDateTime(thisTimeProvider.GetUtcNow().UtcDateTime);
            return new CurrencyConversion(amount, from, to, 1m, today, CurrencyConversion.IdentitySource, CurrencyConversion.Calculate(amount, 1m));
        }

        ErrorOr<ExchangeRateQuote> quote = await thisRateProvider.GetRateAsync(from, to, cancellationToken);
        if(quote.IsError)
        {
            return quote.Errors;
        }

        decimal rate = Math.Round(quote.Value.Rate, CurrencyConversion.RateDecimals, MidpointRounding.AwayFromZero);
        if(rate <= 0m)
        {
            return ExchangeRateErrors.ProviderUnavailable(from, to, "the rate is too small to be stored");
        }
        return new CurrencyConversion(
            amount, from, to, rate, quote.Value.Date, quote.Value.Source, CurrencyConversion.Calculate(amount, rate)
        );
    }
    #endregion
}
