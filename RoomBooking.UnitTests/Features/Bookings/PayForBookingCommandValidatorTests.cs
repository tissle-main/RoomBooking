using RoomBooking.Testing;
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
}
