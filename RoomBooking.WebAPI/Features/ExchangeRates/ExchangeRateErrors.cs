using ErrorOr;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Features.ExchangeRates;

public static class ExchangeRateErrors
{
    public const string UnsupportedCurrencyErrorCode = "ExchangeRate.UnsupportedCurrency";
    public const string ProviderUnavailableErrorCode = "ExchangeRate.ProviderUnavailable";

    /// <summary>The rate provider has no rate for the pair. Reported for the <c>currency</c> field of the request.</summary>
    public static Error UnsupportedCurrency(string from, string to)
    {
        return Error.Validation(
            UnsupportedCurrencyErrorCode,
            $"Currency '{from}' is not supported: no exchange rate from {from} to {to} is available.",
            new Dictionary<string, object> { [ErrorExtensions.PropertyNameMetadataKey] = "Currency" }
        );
    }

    /// <summary>The rate could not be fetched, so the converted amount is unknown and the payment is not started.</summary>
    public static Error ProviderUnavailable(string from, string to, string detail)
    {
        return Error.Failure(
            ProviderUnavailableErrorCode,
            $"The exchange rate from {from} to {to} is unavailable right now ({detail}). The payment was not started; try again later."
        );
    }
}
