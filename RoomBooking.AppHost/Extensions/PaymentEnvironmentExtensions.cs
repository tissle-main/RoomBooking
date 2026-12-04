using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;

namespace RoomBooking.AppHost.Extensions;

public static class PaymentEnvironmentExtensions
{
    public const string WebhookPath = "/api/payments/webhook";

    /// <summary>
    /// Wires the Web API and the payment simulator to each other and shares the webhook signing secret between them.
    /// The simulator sends its webhooks to one Web API only: pass <paramref name="receivesWebhooks"/> = <c>false</c> for any other instance.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithPaymentEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        PaymentSettings settings,
        IResourceBuilder<ParameterResource> webhookSecret,
        IResourceBuilder<DotnetProjectResource> paymentSimulator,
        bool receivesWebhooks = true
    )
    {
        webApi.WithEnvironment("Payment__Provider", settings.Provider);
        webApi.WithEnvironment("Payment__WebhookSecret", webhookSecret);
        webApi.WithReference(paymentSimulator);
        if(!receivesWebhooks)
        {
            return webApi;
        }

        EndpointReference webApiEndpoint = webApi.GetEndpoint("http");
        paymentSimulator.WithEnvironment("Simulator__WebhookSecret", webhookSecret);
        paymentSimulator.WithEnvironment("Simulator__WebhookUrl", ReferenceExpression.Create($"{webApiEndpoint}{WebhookPath}"));
        return webApi;
    }
}
