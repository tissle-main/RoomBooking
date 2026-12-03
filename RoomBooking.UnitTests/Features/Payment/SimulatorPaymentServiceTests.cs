using System.Net;
using System.Net.Http.Json;
using ErrorOr;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Timeout;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.Payment.Services;

namespace RoomBooking.UnitTests.Features.Payment;

public sealed class SimulatorPaymentServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public List<string> IdempotencyKeys { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            IdempotencyKeys.Add(request.Headers.GetValues(SimulatorPaymentService.IdempotencyKeyHeader).Single());
            return send(request, cancellationToken);
        }
    }

    [Test]
    public async ValueTask CreatePayment_ShouldReturnTimeout_WhenHttpClientTimesOut()
    {
        //Arrange
        StubHandler handler = new(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        SimulatorPaymentService service = CreateService(handler, TimeSpan.FromMilliseconds(50));

        //Act
        ErrorOr<PaymentInitiation> result = await service.CreatePaymentAsync(Guid.NewGuid(), 10m, "UAH", CancellationToken.None);

        //Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.FirstError.Code).IsEqualTo(PaymentErrors.PaymentProviderTimeoutErrorCode);
    }

    [Test]
    public async ValueTask CreatePayment_ShouldReturnTimeout_WhenResiliencePipelineTimesOut()
    {
        //Arrange
        StubHandler handler = new((_, _) => throw new TimeoutRejectedException());
        SimulatorPaymentService service = CreateService(handler);

        //Act
        ErrorOr<PaymentInitiation> result = await service.CreatePaymentAsync(Guid.NewGuid(), 10m, "UAH", CancellationToken.None);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(PaymentErrors.PaymentProviderTimeoutErrorCode);
    }

    [Test]
    public async ValueTask CreatePayment_ShouldRethrow_WhenCallerCancels()
    {
        //Arrange
        StubHandler handler = new(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        SimulatorPaymentService service = CreateService(handler);
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(50));

        //Act
        Func<Task> act = async () => await service.CreatePaymentAsync(Guid.NewGuid(), 10m, "UAH", cancellation.Token);

        //Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    [Test]
    public async ValueTask CreatePayment_ShouldSendAttemptIdAsIdempotencyKey()
    {
        //Arrange
        Guid attemptId = Guid.NewGuid();
        StubHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = JsonContent.Create(new { paymentId = "pay_1" })
        }));
        SimulatorPaymentService service = CreateService(handler);

        //Act
        ErrorOr<PaymentInitiation> result = await service.CreatePaymentAsync(attemptId, 10m, "UAH", CancellationToken.None);

        //Assert
        await Assert.That(result.Value.ProviderPaymentId).IsEqualTo("pay_1");
        await Assert.That(handler.IdempotencyKeys).IsEquivalentTo([attemptId.ToString()]);
    }

    private static SimulatorPaymentService CreateService(StubHandler handler, TimeSpan? timeout = null)
    {
        HttpClient client = new(handler)
        {
            BaseAddress = new Uri("http://simulator.test"),
            Timeout = timeout ?? Timeout.InfiniteTimeSpan
        };
        return new SimulatorPaymentService(client, NullLogger<SimulatorPaymentService>.Instance);
    }
}
