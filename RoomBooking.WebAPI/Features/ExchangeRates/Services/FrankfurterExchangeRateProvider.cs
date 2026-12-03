using System.Net;
using System.Text.Json;
using ErrorOr;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomBooking.WebAPI.Features.ExchangeRates.Options;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

/// <summary>
/// Reads the rate from the Frankfurter v2 API: <c>GET /v2/rate/{from}/{to}</c> answers
/// <c>{"date":"2026-12-03","base":"USD","quote":"EUR","rate":0.91981}</c>, and <c>422</c> for an unknown currency.
/// </summary>
public sealed class FrankfurterExchangeRateProvider(
    HttpClient thisHttpClient,
    IOptions<ExchangeRateOptions> thisOptions,
    ILogger<FrankfurterExchangeRateProvider> thisLogger
) : IExchangeRateProvider
{
    public const string SourcePrefix = "Frankfurter";
    public const string BlendedSourceName = "blended";

    private sealed record class RateResponse(DateOnly? Date, string? Base, string? Quote, decimal? Rate);

    #region IExchangeRateProvider
    public async ValueTask<ErrorOr<ExchangeRateQuote>> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        string? providers = thisOptions.Value.Frankfurter.Providers?.Trim();
        string path = $"/v2/rate/{Uri.EscapeDataString(from)}/{Uri.EscapeDataString(to)}";
        if(!string.IsNullOrEmpty(providers))
        {
            path += $"?providers={Uri.EscapeDataString(providers)}";
        }

        try
        {
            using HttpResponseMessage response = await thisHttpClient.GetAsync(path, cancellationToken);
            if(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
            {
                return ExchangeRateErrors.UnsupportedCurrency(from, to);
            }
            if(!response.IsSuccessStatusCode)
            {
                return ExchangeRateErrors.ProviderUnavailable(from, to, $"Frankfurter answered {(int)response.StatusCode}");
            }

            RateResponse? body = await response.Content.ReadFromJsonAsync<RateResponse>(cancellationToken);
            if(body is not { Date: DateOnly date, Rate: > 0m and decimal rate }
               || !string.Equals(body.Base, from, StringComparison.OrdinalIgnoreCase)
               || !string.Equals(body.Quote, to, StringComparison.OrdinalIgnoreCase))
            {
                return ExchangeRateErrors.ProviderUnavailable(from, to, "Frankfurter returned an unexpected response");
            }
            string source = $"{SourcePrefix}:{(string.IsNullOrEmpty(providers) ? BlendedSourceName : providers)}";
            return new ExchangeRateQuote(from, to, rate, date, source);
        }
        catch(Exception exception) when(exception is HttpRequestException or JsonException)
        {
            thisLogger.LogWarning(exception, "Frankfurter request for the {From}/{To} rate failed.", from, to);
            return ExchangeRateErrors.ProviderUnavailable(from, to, "Frankfurter could not be reached");
        }
        //HttpClient.Timeout throws TaskCanceledException, the resilience pipeline throws TimeoutRejectedException.
        catch(Exception exception) when(exception is TimeoutRejectedException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            thisLogger.LogWarning(exception, "Frankfurter request for the {From}/{To} rate timed out.", from, to);
            return ExchangeRateErrors.ProviderUnavailable(from, to, "Frankfurter did not answer in time");
        }
    }
    #endregion
}
