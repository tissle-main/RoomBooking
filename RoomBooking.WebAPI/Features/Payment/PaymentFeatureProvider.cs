using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.Payment.Export;
using RoomBooking.WebAPI.Features.Payment.Export.Services;
using RoomBooking.WebAPI.Features.Payment.Options;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;

namespace RoomBooking.WebAPI.Features.Payment;

public sealed class PaymentFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<PaymentOptions>()
            .BindConfiguration(PaymentOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IWebhookSignatureVerifier, HmacWebhookSignatureVerifier>();
        //The format of the accounting export; another format is another IPaymentExportWriter.
        builder.Services.AddSingleton<IPaymentExportWriter, CsvPaymentExportWriter>();

        string providerKey = $"{PaymentOptions.SectionName}:{nameof(PaymentOptions.Provider)}";
        string providerName = builder.Configuration[providerKey] ?? nameof(PaymentProvider.Simulator);
        if(!Enum.TryParse(providerName, ignoreCase: true, out PaymentProvider provider) || !Enum.IsDefined(provider))
        {
            throw new InvalidOperationException(
                $"'{providerKey}' has unsupported value '{providerName}'. Supported: {string.Join(", ", Enum.GetNames<PaymentProvider>())}."
            );
        }
        switch(provider)
        {
            case PaymentProvider.Simulator:
                builder.Services.AddHttpClient<IPaymentService, SimulatorPaymentService>((services, client) =>
                {
                    client.BaseAddress = new Uri(services.GetRequiredService<IOptions<PaymentOptions>>().Value.SimulatorBaseUrl);
                });
                break;
        }
    }
    public override void MapEndpoints(WebApplication app)
    {
        app.MapPaymentWebhookEndpoint();
        app.MapExportPaymentsEndpoint();
    }
    #endregion
}
