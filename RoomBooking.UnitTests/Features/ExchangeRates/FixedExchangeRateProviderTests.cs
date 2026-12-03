using ErrorOr;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.ExchangeRates.Options;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.UnitTests.Features.ExchangeRates;

public sealed class FixedExchangeRateProviderTests
{
    private static FixedExchangeRateProvider Provider { get; } = new(MsOptions.Create(new ExchangeRateOptions
    {
        Provider = ExchangeRateProviderKind.Fixed,
        Fixed = new FixedExchangeRateOptions
        {
            BaseCurrency = "EUR",
            Rates = new Dictionary<string, decimal> { ["usd"] = 1.25m, ["UAH"] = 50m },
            RateDate = new DateOnly(2026, 12, 1)
        }
    }));

    [Test]
    [Arguments("EUR", "USD", 1.25)]
    [Arguments("USD", "EUR", 0.8)]
    [Arguments("USD", "UAH", 40)]
    [Arguments("UAH", "EUR", 0.02)]
    public async ValueTask GetRate_ShouldReturnConfiguredOrCrossRate(string from, string to, decimal expected, CancellationToken cancellationToken)
    {
        //Act
        ErrorOr<ExchangeRateQuote> result = await Provider.GetRateAsync(from, to, cancellationToken);

        //Assert
        await Assert.That(result.Value).IsEqualTo(new ExchangeRateQuote(from, to, expected, new DateOnly(2026, 12, 1), FixedExchangeRateProvider.SourceName));
    }

    [Test]
    public async ValueTask GetRate_ShouldReturnUnsupportedCurrency_WhenRateIsNotConfigured(CancellationToken cancellationToken)
    {
        //Act
        ErrorOr<ExchangeRateQuote> result = await Provider.GetRateAsync("CHF", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.UnsupportedCurrencyErrorCode);
    }
}
