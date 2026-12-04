using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;

namespace RoomBooking.UnitTests.Features.ExchangeRates;

public sealed class CurrencyConversionTests
{
    [Test]
    public async ValueTask Calculate_ShouldGive80Eur_For100UsdAtRate08()
    {
        //Act (1 EUR = 1.25 USD, so 1 USD = 0.8 EUR)
        decimal amountTarget = CurrencyConversion.Calculate(100m, 0.8m);

        //Assert
        await Assert.That(amountTarget).IsEqualTo(80.00m);
    }

    [Test]
    public async ValueTask Calculate_ShouldKeepAmount_AtRate1()
    {
        //Act
        decimal amountTarget = CurrencyConversion.Calculate(100m, 1m);

        //Assert
        await Assert.That(amountTarget).IsEqualTo(100.00m);
    }

    [Test]
    [Arguments(100, 0.333333333333, 33.33)]
    [Arguments(0.05, 0.5, 0.03)] //0.025 rounds half away from zero
    [Arguments(1000000, 0.000050018, 50.02)]
    public async ValueTask Calculate_ShouldRoundToCentsHalfAwayFromZero(decimal amount, decimal rate, decimal expected)
    {
        //Act
        decimal amountTarget = CurrencyConversion.Calculate(amount, rate);

        //Assert
        await Assert.That(amountTarget).IsEqualTo(expected);
    }

    [Test]
    public async ValueTask Recalculate_ShouldRepeatStoredResult_FromStoredValues()
    {
        //Arrange
        CurrencyConversion conversion = new(
            100m, "USD", "EUR", 0.8m, new DateOnly(2026, 12, 1), "Test", CurrencyConversion.Calculate(100m, 0.8m)
        );
        PaymentAttemptEntity attempt = new();
        conversion.ApplyTo(attempt);

        //Act
        decimal? recalculated = CurrencyConversion.Recalculate(attempt);

        //Assert
        await Assert.That(recalculated).IsEqualTo(80.00m);
        await Assert.That(attempt.AmountTarget).IsEqualTo(recalculated);
        await Assert.That(attempt.Amount).IsEqualTo(100m);
        await Assert.That(attempt.Currency).IsEqualTo("USD");
        await Assert.That(attempt.ExchangeRate).IsEqualTo(0.8m);
        await Assert.That(attempt.ExchangeRateDate).IsEqualTo(new DateOnly(2026, 12, 1));
        await Assert.That(attempt.ExchangeRateSource).IsEqualTo("Test");
    }
}
