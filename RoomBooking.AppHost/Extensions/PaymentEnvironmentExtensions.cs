using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;

namespace RoomBooking.AppHost.Extensions;

public static class PaymentEnvironmentExtensions
{
    public const string WebhookPath = "/api/payments/webhook";

    /// <summary>
    /// Wires the Web API and the payment simulator to each other and shares the webhook signing secret between them.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithPaymentEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        PaymentSettings settings,
        IResourceBuilder<ParameterResource> webhookSecret,
        IResourceBuilder<DotnetProjectResource> paymentSimulator
    )
    {
        webApi.WithEnvironment("Payment__Provider", settings.Provider);
        webApi.WithEnvironment("Payment__WebhookSecret", webhookSecret);
        webApi.WithReference(paymentSimulator);

        EndpointReference webApiEndpoint = webApi.GetEndpoint("http");
        paymentSimulator.WithEnvironment("Simulator__WebhookSecret", webhookSecret);
        paymentSimulator.WithEnvironment("Simulator__WebhookUrl", ReferenceExpression.Create($"{webApiEndpoint}{WebhookPath}"));
        return webApi;
    }
}
