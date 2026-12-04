using RoomBooking.Testing;
using System.Globalization;
using FluentValidation.TestHelper;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.UnitTests.Features.Bookings;

public sealed class PayForBookingCommandValidatorTests
{
    public PayForBookingCommandValidator Validator { get; } = new();

    [Test]
    [Arguments("USD")]
    [Arguments("EUR")]
    [Arguments("UAH")]
    public async ValueTask Validator_ShouldPass_ForUpperCaseCurrencyCode(string currency, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = TestCommands.PayForBooking() with { Currency = currency };

        //Act
        TestValidationResult<PayForBookingCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Test]
    [Arguments("")]
    [Arguments("usd")]
    [Arguments("US")]
    [Arguments("US1")]
    [Arguments("EURO")]
    public async ValueTask Validator_ShouldNotPass_ForMalformedCurrencyCode(string currency, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = TestCommands.PayForBooking() with { Currency = currency };

        //Act
        TestValidationResult<PayForBookingCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(c => c.Currency);
    }

    /// <summary>Decimal values are passed as text, so the scale written in the test (100.500) reaches the validator as it is.</summary>
    [Test]
    [Arguments("0.01")]
    [Arguments("1")]
    [Arguments("100.5")]
    [Arguments("100.50")]
    [Arguments("100.500")] //trailing zeros are not extra precision
    [Arguments("9999999999999999.99")] //the largest amount decimal(18,2) stores
    public async ValueTask Validator_ShouldPass_ForStorablePrice(string price, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = TestCommands.PayForBooking() with { Price = decimal.Parse(price, CultureInfo.InvariantCulture) };

        //Act
        TestValidationResult<PayForBookingCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Test]
    [Arguments("0")]
    [Arguments("-1")]
    [Arguments("0.001")]
    [Arguments("100.005")] //the database would store 100.01 while the provider charged 100.005
    [Arguments("10000000000000000")] //17 digits before the point do not fit decimal(18,2)
    public async ValueTask Validator_ShouldNotPass_ForPriceOutOfRangeOrPrecision(string price, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = TestCommands.PayForBooking() with { Price = decimal.Parse(price, CultureInfo.InvariantCulture) };

        //Act
        TestValidationResult<PayForBookingCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(c => c.Price);
    }
}
