using System.Net;
using ErrorOr;
using Polly.Timeout;

namespace RoomBooking.WebAPI.Features.Payment.Services;

public sealed class SimulatorPaymentService(HttpClient thisHttpClient, ILogger<SimulatorPaymentService> thisLogger) : IPaymentService
{
    public const string CreatePaymentPath = "/payments";
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    #region IPaymentService
    public async ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(Guid attemptId, decimal amount, string currency, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, CreatePaymentPath)
        {
            Content = JsonContent.Create(new SimulatorCreatePaymentRequest(attemptId.ToString(), amount, currency))
        };
        //The attempt id makes retries of the same request safe on the provider side.
        request.Headers.Add(IdempotencyKeyHeader, attemptId.ToString());

        try
        {
            using HttpResponseMessage response = await thisHttpClient.SendAsync(request, cancellationToken);
            //Only a client error is a clear refusal: the provider read the request and did not register the payment.
            //A server error may come after the payment was registered, so its result is unknown, and so is a client error that
            //only says "not now": a request timeout, a request with the same key still in progress, or too many requests.
            if(IsRefusal(response.StatusCode))
            {
                return PaymentErrors.PaymentProviderUnavailable($"status code {(int)response.StatusCode}");
            }
            if(!response.IsSuccessStatusCode)
            {
                thisLogger.LogWarning("Payment simulator answered {StatusCode} for attempt {AttemptId}; the result is unknown.", (int)response.StatusCode, attemptId);
                return PaymentErrors.PaymentProviderResultUnknown($"status code {(int)response.StatusCode}");
            }
            SimulatorCreatePaymentResponse? body = await response.Content.ReadFromJsonAsync<SimulatorCreatePaymentResponse>(cancellationToken);
            if(string.IsNullOrWhiteSpace(body?.PaymentId))
            {
                return PaymentErrors.PaymentProviderResultUnknown("the response has no payment id");
            }
            return new PaymentInitiation(body.PaymentId);
        }
        //A broken connection may break before or after the provider registered the payment, and the body may be cut off in transit;
        //either way the result is unknown. Resending the same idempotency key is safe even if the request never arrived.
        catch(Exception exception) when(exception is HttpRequestException or System.Text.Json.JsonException)
        {
            thisLogger.LogWarning(exception, "Payment simulator request for attempt {AttemptId} failed; the result is unknown.", attemptId);
            return PaymentErrors.PaymentProviderResultUnknown(exception.Message);
        }
        //HttpClient.Timeout throws TaskCanceledException, the resilience pipeline throws TimeoutRejectedException.
        catch(Exception exception) when(exception is TimeoutRejectedException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            thisLogger.LogWarning(exception, "Payment simulator request for attempt {AttemptId} timed out.", attemptId);
            return PaymentErrors.PaymentProviderTimeout();
        }
    }
    #endregion

    private static bool IsRefusal(HttpStatusCode status)
    {
        return (int)status is >= 400 and < 500
               && status is not (HttpStatusCode.RequestTimeout or HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests);
    }
}
