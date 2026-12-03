using ErrorOr;
using RoomBooking.Testing;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;

namespace RoomBooking.UnitTests.Features.ExchangeRates;

public sealed class CurrencyConverterTests
{
    [Test]
    public async ValueTask Convert_ShouldGive80Eur_For100Usd_When1EurIs125Usd(CancellationToken cancellationToken)
    {
        //Arrange
        TestExchangeRateProvider provider = new();
        CurrencyConverter converter = new(provider, TestClock.Create());

        //Act
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(100m, "USD", "EUR", cancellationToken);

        //Assert
        CurrencyConversion conversion = result.Value;
        await Assert.That(conversion.AmountTarget).IsEqualTo(80.00m);
        await Assert.That(conversion.Amount).IsEqualTo(100m);
        await Assert.That(conversion.Currency).IsEqualTo("USD");
        await Assert.That(conversion.TargetCurrency).IsEqualTo("EUR");
        await Assert.That(conversion.Rate).IsEqualTo(0.8m);
        await Assert.That(conversion.RateDate).IsEqualTo(TestExchangeRateProvider.RateDate);
        await Assert.That(conversion.Source).IsEqualTo(TestExchangeRateProvider.SourceName);
        await Assert.That(provider.Calls).IsEqualTo(1);
    }

    [Test]
    public async ValueTask Convert_ShouldWorkForAnyTargetCurrency(CancellationToken cancellationToken)
    {
        //Arrange
        CurrencyConverter converter = new(new TestExchangeRateProvider(), TestClock.Create());

        //Act (1 USD = 50 / 1.25 = 40 UAH)
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(10m, "USD", "UAH", cancellationToken);

        //Assert
        await Assert.That(result.Value.Rate).IsEqualTo(40m);
        await Assert.That(result.Value.AmountTarget).IsEqualTo(400.00m);
    }

    [Test]
    public async ValueTask Convert_ShouldNotAskProvider_WhenCurrenciesAreTheSame(CancellationToken cancellationToken)
    {
        //Arrange
        TestExchangeRateProvider provider = new();
        CurrencyConverter converter = new(provider, TestClock.Create());

        //Act
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(100m, "EUR", "EUR", cancellationToken);

        //Assert
        CurrencyConversion conversion = result.Value;
        await Assert.That(conversion.AmountTarget).IsEqualTo(100.00m);
        await Assert.That(conversion.Rate).IsEqualTo(1m);
        await Assert.That(conversion.RateDate).IsEqualTo(DateOnly.FromDateTime(TestClock.Start.UtcDateTime));
        await Assert.That(conversion.Source).IsEqualTo(CurrencyConversion.IdentitySource);
        await Assert.That(provider.Calls).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Convert_ShouldRoundRateToStoredScale(CancellationToken cancellationToken)
    {
        //Arrange (1 UAH = 1 / 3 EUR, which has no exact decimal form)
        TestExchangeRateProvider provider = new();
        provider.Rates["UAH"] = 3m;
        CurrencyConverter converter = new(provider, TestClock.Create());

        //Act
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(100m, "UAH", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.Value.Rate).IsEqualTo(0.333333333333m);
        await Assert.That(result.Value.AmountTarget).IsEqualTo(CurrencyConversion.Calculate(100m, result.Value.Rate));
    }

    [Test]
    public async ValueTask Convert_ShouldReturnProviderError_WhenRateIsUnavailable(CancellationToken cancellationToken)
    {
        //Arrange
        CurrencyConverter converter = new(new TestExchangeRateProvider { IsUnavailable = true }, TestClock.Create());

        //Act
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(100m, "USD", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
    }

    [Test]
    public async ValueTask Convert_ShouldReturnUnsupportedCurrency_WhenProviderHasNoRate(CancellationToken cancellationToken)
    {
        //Arrange
        CurrencyConverter converter = new(new TestExchangeRateProvider(), TestClock.Create());

        //Act
        ErrorOr<CurrencyConversion> result = await converter.ConvertAsync(100m, "XYZ", "EUR", cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.UnsupportedCurrencyErrorCode);
        await Assert.That(result.FirstError.Type).IsEqualTo(ErrorType.Validation);
    }
}
