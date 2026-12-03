using System.Net;
using System.Text;
using ErrorOr;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Timeout;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.ExchangeRates.Options;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.UnitTests.Features.ExchangeRates;

public sealed class FrankfurterExchangeRateProviderTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public List<Uri> RequestUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUris.Add(request.RequestUri!);
            return send(request, cancellationToken);
        }
    }

    [Test]
    public async ValueTask GetRate_ShouldReadV2Response_AndReportBlendedSource(CancellationToken cancellationToken)
    {
        //Arrange
        StubHandler handler = Answer(HttpStatusCode.OK, """{"date":"2026-12-02","base":"USD","quote":"EUR","rate":0.91981}""");
        FrankfurterExchangeRateProvider provider = CreateProvider(handler);

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.Value).IsEqualTo(new ExchangeRateQuote("USD", "EUR", 0.91981m, new DateOnly(2026, 12, 2), "Frankfurter:blended"));
        await Assert.That(handler.RequestUris.Single().ToString()).IsEqualTo("https://frankfurter.test/v2/rate/USD/EUR");
    }

    [Test]
    public async ValueTask GetRate_ShouldAskConfiguredProviders(CancellationToken cancellationToken)
    {
        //Arrange
        StubHandler handler = Answer(HttpStatusCode.OK, """{"date":"2026-12-02","base":"USD","quote":"EUR","rate":0.91981}""");
        FrankfurterExchangeRateProvider provider = CreateProvider(handler, providers: "ecb");

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.Value.Source).IsEqualTo("Frankfurter:ecb");
        await Assert.That(handler.RequestUris.Single().ToString()).IsEqualTo("https://frankfurter.test/v2/rate/USD/EUR?providers=ecb");
    }

    [Test]
    [Arguments(HttpStatusCode.UnprocessableEntity, """{"status":422,"message":"invalid currency: XYZ"}""")]
    [Arguments(HttpStatusCode.NotFound, """{"message":"not found"}""")]
    public async ValueTask GetRate_ShouldReturnUnsupportedCurrency_WhenFrankfurterDoesNotKnowIt(
        HttpStatusCode status,
        string body,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        FrankfurterExchangeRateProvider provider = CreateProvider(Answer(status, body));

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("XYZ", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.UnsupportedCurrencyErrorCode);
    }

    [Test]
    public async ValueTask GetRate_ShouldReturnUnavailable_WhenFrankfurterFails(CancellationToken cancellationToken)
    {
        //Arrange
        FrankfurterExchangeRateProvider provider = CreateProvider(Answer(HttpStatusCode.ServiceUnavailable, ""));

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
    }

    [Test]
    public async ValueTask GetRate_ShouldReturnUnavailable_WhenFrankfurterIsUnreachable(CancellationToken cancellationToken)
    {
        //Arrange
        FrankfurterExchangeRateProvider provider = CreateProvider(new StubHandler((_, _) => throw new HttpRequestException("connection refused")));

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
    }

    [Test]
    public async ValueTask GetRate_ShouldReturnUnavailable_WhenFrankfurterTimesOut(CancellationToken cancellationToken)
    {
        //Arrange
        FrankfurterExchangeRateProvider provider = CreateProvider(new StubHandler((_, _) => throw new TimeoutRejectedException()));

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
    }

    [Test]
    [Arguments("""{"date":"2026-12-02","base":"USD","quote":"GBP","rate":0.85}""")]
    [Arguments("""{"date":"2026-12-02","base":"USD","quote":"EUR","rate":0}""")]
    [Arguments("""{"base":"USD","quote":"EUR","rate":0.92}""")]
    [Arguments("not json")]
    public async ValueTask GetRate_ShouldReturnUnavailable_WhenResponseIsUnexpected(string body, CancellationToken cancellationToken)
    {
        //Arrange
        FrankfurterExchangeRateProvider provider = CreateProvider(Answer(HttpStatusCode.OK, body));

        //Act
        ErrorOr<ExchangeRateQuote> result = await provider.GetRateAsync("USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
    }

    private static StubHandler Answer(HttpStatusCode status, string body)
    {
        return new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));
    }

    private static FrankfurterExchangeRateProvider CreateProvider(StubHandler handler, string? providers = null)
    {
        HttpClient client = new(handler) { BaseAddress = new Uri("https://frankfurter.test") };
        ExchangeRateOptions options = new() { Frankfurter = new FrankfurterOptions { Providers = providers } };
        return new FrankfurterExchangeRateProvider(client, MsOptions.Create(options), NullLogger<FrankfurterExchangeRateProvider>.Instance);
    }
}
