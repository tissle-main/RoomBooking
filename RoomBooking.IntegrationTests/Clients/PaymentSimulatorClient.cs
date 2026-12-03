using RoomBooking.Testing;
using System.Net;
using System.Text.Json;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Clients;

public static class PaymentSimulatorClient
{
    public static async ValueTask<SimulatorDelivery> SimulateAsync(
        this AppFixture app,
        string action,
        string paymentId,
        CancellationToken cancellationToken,
        bool invalidSignature = false
    )
    {
        string query = invalidSignature ? "?invalidSignature=true" : "";
        using HttpResponseMessage response = await app.PaymentSimulatorHttpClient.PostAsync(
            $"/sim/payments/{Uri.EscapeDataString(paymentId)}/{action}{query}",
            content: null,
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SimulatorDelivery>(JsonSerializerOptions.Web, cancellationToken))!;
    }

    public static async ValueTask<SimulatorDelivery> SimulateUnknownPaymentAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await app.PaymentSimulatorHttpClient.PostAsync("/sim/unknown-payment", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SimulatorDelivery>(JsonSerializerOptions.Web, cancellationToken))!;
    }

    /// <summary>Starts the payment and lets the simulator report success for it.</summary>
    public static async ValueTask<PayForBookingResponse> PayAndSucceedAsync(this AppFixture app, PayForBookingCommand command, CancellationToken cancellationToken)
    {
        using HttpResponseMessage payResponse = await app.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        if(payResponse.StatusCode != HttpStatusCode.Accepted)
        {
            throw new InvalidOperationException($"Payment was not accepted: {(int)payResponse.StatusCode} {await payResponse.Content.ReadAsStringAsync(cancellationToken)}");
        }
        PayForBookingResponse payment = (await payResponse.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        SimulatorDelivery delivery = await app.SimulateAsync("succeed", payment.ProviderPaymentId, cancellationToken);
        if(delivery.WebhookStatusCode != (int)HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Webhook delivery failed: {delivery.WebhookStatusCode} {delivery.WebhookResponse}");
        }
        return payment;
    }
}
