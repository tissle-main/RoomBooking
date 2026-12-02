using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace RoomBooking.PaymentSimulator;

/// <summary>
/// Posts events to the Room Booking webhook, signed as <c>sha256=hex(HMACSHA256(secret, "{timestamp}.{body}"))</c>.
/// </summary>
public sealed class WebhookSender(HttpClient thisHttpClient, IOptions<SimulatorOptions> thisOptions, ILogger<WebhookSender> thisLogger)
{
    public const string TimestampHeader = "X-Webhook-Timestamp";
    public const string SignatureHeader = "X-Webhook-Signature";

    public async Task<DeliveryResult> SendAsync(SimulatedEvent webhookEvent, bool invalidSignature, CancellationToken cancellationToken)
    {
        SimulatorOptions options = thisOptions.Value;
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(webhookEvent, JsonSerializerOptions.Web);
        string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string secret = invalidSignature ? $"wrong-{options.WebhookSecret}" : options.WebhookSecret;
        byte[] signedData = [.. Encoding.UTF8.GetBytes($"{timestamp}."), .. body];
        byte[] signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signedData);

        using HttpRequestMessage request = new(HttpMethod.Post, options.WebhookUrl);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(TimestampHeader, timestamp);
        request.Headers.Add(SignatureHeader, $"sha256={Convert.ToHexStringLower(signature)}");

        try
        {
            using HttpResponseMessage response = await thisHttpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            thisLogger.LogInformation(
                "Delivered {Type} event {EventId} for {PaymentId}: {StatusCode}",
                webhookEvent.Type, webhookEvent.EventId, webhookEvent.PaymentId, (int)response.StatusCode
            );
            return new DeliveryResult(webhookEvent.EventId, webhookEvent.Type, webhookEvent.PaymentId, !invalidSignature, (int)response.StatusCode, responseBody);
        }
        catch(HttpRequestException exception)
        {
            thisLogger.LogWarning(exception, "Delivery of event {EventId} failed.", webhookEvent.EventId);
            return new DeliveryResult(webhookEvent.EventId, webhookEvent.Type, webhookEvent.PaymentId, !invalidSignature, null, exception.Message);
        }
    }
}
