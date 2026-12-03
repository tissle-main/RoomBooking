using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;

namespace RoomBooking.AppHost.Extensions;

public static class ExchangeRateEnvironmentExtensions
{
    /// <summary>Forwards the exchange rate source and, for the <c>Fixed</c> provider, its rates to the Web API.</summary>
    public static IResourceBuilder<DotnetProjectResource> WithExchangeRateEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        ExchangeRateSettings settings
    )
    {
        webApi.WithEnvironment("ExchangeRates__Provider", settings.Provider);
        if(!string.IsNullOrWhiteSpace(settings.FrankfurterBaseUrl))
        {
            webApi.WithEnvironment("ExchangeRates__Frankfurter__BaseUrl", settings.FrankfurterBaseUrl);
        }
        if(!string.IsNullOrWhiteSpace(settings.FrankfurterProviders))
        {
            webApi.WithEnvironment("ExchangeRates__Frankfurter__Providers", settings.FrankfurterProviders);
        }
        if(!string.IsNullOrWhiteSpace(settings.FixedBaseCurrency))
        {
            webApi.WithEnvironment("ExchangeRates__Fixed__BaseCurrency", settings.FixedBaseCurrency);
        }
        foreach((string currency, string rate) in settings.FixedRates)
        {
            webApi.WithEnvironment($"ExchangeRates__Fixed__Rates__{currency}", rate);
        }
        if(!string.IsNullOrWhiteSpace(settings.FixedRateDate))
        {
            webApi.WithEnvironment("ExchangeRates__Fixed__RateDate", settings.FixedRateDate);
        }

        return webApi;
    }
}
