using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.ExchangeRates.Options;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;

namespace RoomBooking.WebAPI.Features.ExchangeRates;

public sealed class ExchangeRateFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<ExchangeRateOptions>()
            .BindConfiguration(ExchangeRateOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddScoped<ICurrencyConverter, CurrencyConverter>();

        string providerKey = $"{ExchangeRateOptions.SectionName}:{nameof(ExchangeRateOptions.Provider)}";
        string providerName = builder.Configuration[providerKey] ?? nameof(ExchangeRateProviderKind.Frankfurter);
        if(!Enum.TryParse(providerName, ignoreCase: true, out ExchangeRateProviderKind provider) || !Enum.IsDefined(provider))
        {
            throw new InvalidOperationException(
                $"'{providerKey}' has unsupported value '{providerName}'. Supported: {string.Join(", ", Enum.GetNames<ExchangeRateProviderKind>())}."
            );
        }
        switch(provider)
        {
            case ExchangeRateProviderKind.Frankfurter:
                builder.Services.AddHttpClient<IExchangeRateProvider, FrankfurterExchangeRateProvider>((services, client) =>
                {
                    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<ExchangeRateOptions>>().Value.Frankfurter.BaseUrl);
                });
                break;
            case ExchangeRateProviderKind.Fixed:
                builder.Services.AddSingleton<IExchangeRateProvider, FixedExchangeRateProvider>();
                break;
        }
    }
    #endregion
}
