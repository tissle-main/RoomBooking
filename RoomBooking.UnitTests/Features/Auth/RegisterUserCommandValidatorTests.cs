using RoomBooking.Testing;
using FluentValidation.TestHelper;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;

namespace RoomBooking.UnitTests.Features.Auth;

public sealed class RegisterUserCommandValidatorTests
{
    public RegisterUserCommandValidator Validator { get; } = new();

    [Test]
    public async ValueTask Validator_ShouldPass_WhenCommandIsValid(CancellationToken cancellationToken)
    {
        //Arrange
        RegisterUserCommand command = TestCommands.RegisterUser();

        //Act
        TestValidationResult<RegisterUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Test]
    public async ValueTask Validator_ShouldNotPass_WhenEmailIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        RegisterUserCommand command = TestCommands.RegisterUser(email: TestUsers.InvalidEmail);

        //Act
        TestValidationResult<RegisterUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(c => c.Email);
    }

    [Test]
    [Arguments(TestUsers.TooShortPassword)]
    [Arguments(TestUsers.PasswordWithoutUppercase)]
    [Arguments(TestUsers.PasswordWithoutLowercase)]
    [Arguments(TestUsers.PasswordWithoutDigits)]
    public async ValueTask Validator_ShouldNotPass_WhenPasswordBreaksARule(string password, CancellationToken cancellationToken)
    {
        //Arrange
        RegisterUserCommand command = TestCommands.RegisterUser(password: password);

        //Act
        TestValidationResult<RegisterUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(c => c.Password);
    }
}
