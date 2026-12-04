using System.Globalization;
using RoomBooking.WebAPI.Features.Payment.Export;

namespace RoomBooking.Testing;

/// <summary>Calls the payment endpoints that a signed-in user can reach.</summary>
public static class PaymentHttpClientExtensions
{
    public static async ValueTask<HttpResponseMessage> SendExportPaymentsAsync(
        this HttpClient httpClient,
        DateOnly date,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.SendExportPaymentsAsync(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), cancellationToken);
    }

    /// <summary>Sends <paramref name="date"/> as it is, so tests can also send a missing or malformed value.</summary>
    public static async ValueTask<HttpResponseMessage> SendExportPaymentsAsync(
        this HttpClient httpClient,
        string? date,
        CancellationToken cancellationToken
    )
    {
        string query = date is null ? "" : $"?date={Uri.EscapeDataString(date)}";
        return await httpClient.GetAsync($"{ExportPaymentsEndpoint.UrlPath}{query}", cancellationToken);
    }
}
