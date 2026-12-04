using System.Net;
using RoomBooking.IntegrationTests.Clients;

namespace RoomBooking.IntegrationTests;

/// <summary>
/// Status-code assertions that, when they fail, also show what the application returned: the request, the status and the
/// response body (validation errors, ProblemDetails), so a red CI run explains itself without a rerun.
/// </summary>
public static class HttpAssertions
{
    #region Static
    private const int MaxBodyLength = 4000;

    public static async Task ShouldHaveStatusAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        if(response.StatusCode == expected)
        {
            return;
        }

        string request = response.RequestMessage is { } message
            ? $"{message.Method} {message.RequestUri?.PathAndQuery}"
            : "request";
        string body = await ReadBodyAsync(response);
        await Assert.That(response.StatusCode).IsEqualTo(expected)
            .Because($"{request} returned {Describe(response.StatusCode)}, response body: {body}");
    }

    public static async Task ShouldHaveWebhookStatusAsync(this SimulatorDelivery delivery, HttpStatusCode expected)
    {
        if(delivery.WebhookStatusCode == (int)expected)
        {
            return;
        }

        string actual = delivery.WebhookStatusCode is int status ? Describe((HttpStatusCode)status) : "no response";
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)expected)
            .Because($"the webhook for '{delivery.Type}' (event {delivery.EventId}, payment {delivery.PaymentId}) returned {actual}, response body: {Shorten(delivery.WebhookResponse)}");
    }

    private static string Describe(HttpStatusCode status)
    {
        return $"{(int)status} {status}";
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response)
    {
        try
        {
            return Shorten(await response.Content.ReadAsStringAsync());
        }
        catch(ObjectDisposedException)
        {
            return "<not available: the response was disposed>";
        }
    }

    private static string Shorten(string? body)
    {
        if(string.IsNullOrWhiteSpace(body))
        {
            return "<empty>";
        }
        return body.Length <= MaxBodyLength ? body : $"{body[..MaxBodyLength]}… ({body.Length} characters)";
    }
    #endregion
}
