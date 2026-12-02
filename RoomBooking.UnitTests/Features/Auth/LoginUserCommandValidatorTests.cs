using RoomBooking.Testing;
using FluentValidation.TestHelper;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;

namespace RoomBooking.UnitTests.Features.Auth;

public sealed class LoginUserCommandValidatorTests
{
    public LoginUserCommandValidator Validator { get; } = new();

    [Test]
    public async ValueTask Validator_ShouldPass_WhenCommandIsValid(CancellationToken cancellationToken)
    {
        //Arrange
        LoginUserCommand command = TestCommands.LoginUser();

        //Act
        TestValidationResult<LoginUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Test]
    public async ValueTask Validator_ShouldNotPass_WhenEmailIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        LoginUserCommand command = TestCommands.LoginUser(email: TestUsers.InvalidEmail);

        //Act
        TestValidationResult<LoginUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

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
        LoginUserCommand command = TestCommands.LoginUser(password: password);

        //Act
        TestValidationResult<LoginUserCommand> result = await Validator.TestValidateAsync(command, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(c => c.Password);
    }
}
