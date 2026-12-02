using System.Net;
using System.Text.Json;
using RoomBooking.WebAPI.Features.Payment.Webhook;

namespace RoomBooking.IntegrationTests.Clients;

/// <summary>What the simulator reports after it posted an event to the Room Booking webhook.</summary>
public sealed record class SimulatorDelivery(
    string EventId,
    string Type,
    string PaymentId,
    bool SignatureValid,
    int? WebhookStatusCode,
    string WebhookResponse
)
{
    public PaymentWebhookResponse? ReadWebhookResponse()
    {
        return WebhookStatusCode == (int)HttpStatusCode.OK
            ? JsonSerializer.Deserialize<PaymentWebhookResponse>(WebhookResponse, JsonSerializerOptions.Web)
            : null;
    }
}
