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
            if(!response.IsSuccessStatusCode)
            {
                return PaymentErrors.PaymentProviderUnavailable($"status code {(int)response.StatusCode}");
            }
            SimulatorCreatePaymentResponse? body = await response.Content.ReadFromJsonAsync<SimulatorCreatePaymentResponse>(cancellationToken);
            if(string.IsNullOrWhiteSpace(body?.PaymentId))
            {
                return PaymentErrors.PaymentProviderUnavailable("the response has no payment id");
            }
            return new PaymentInitiation(body.PaymentId);
        }
        catch(HttpRequestException exception)
        {
            thisLogger.LogWarning(exception, "Payment simulator request for attempt {AttemptId} failed.", attemptId);
            return PaymentErrors.PaymentProviderUnavailable(exception.Message);
        }
        //HttpClient.Timeout throws TaskCanceledException, the resilience pipeline throws TimeoutRejectedException.
        catch(Exception exception) when(exception is TimeoutRejectedException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            thisLogger.LogWarning(exception, "Payment simulator request for attempt {AttemptId} timed out.", attemptId);
            return PaymentErrors.PaymentProviderTimeout();
        }
    }
    #endregion
}
