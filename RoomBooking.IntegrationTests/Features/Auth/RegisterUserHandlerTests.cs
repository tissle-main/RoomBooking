using RoomBooking.Testing;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;

namespace RoomBooking.IntegrationTests.Features.Auth;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class RegisterUserHandlerTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Handler_ShouldCreateUser(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RegisterUserCommand command = TestCommands.RegisterUser();

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendRegisterUserAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            UserEntity? user = await db.Users.SingleOrDefaultAsync(cancellationToken);
            await Assert.That(user).IsNotNull();
            await Assert.That(user.Email).IsEqualTo(command.Email);
        });
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserExists(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, string password) = await thisApp.AddUserAsync(cancellationToken);
        RegisterUserCommand command = new(user.Email!, password);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendRegisterUserAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    /// <summary>
    /// Each validation rule is checked by the validator unit tests; this only checks that the endpoint runs the validator.
    /// </summary>
    [Test]
    public async ValueTask Handler_ShouldFail_WhenCommandIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RegisterUserCommand command = TestCommands.RegisterUser(email: TestUsers.InvalidEmail);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendRegisterUserAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    /// <summary>Both fields fail with the same validator code (<c>NotEmptyValidator</c>); each must get its own entry.</summary>
    [Test]
    public async ValueTask Handler_ShouldReportEachField_WhenFieldsFailWithSameCode(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RegisterUserCommand command = TestCommands.RegisterUser(email: "", password: "");

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendRegisterUserAsync(command, cancellationToken);
        HttpValidationProblemDetails? problem = await message.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(problem).IsNotNull();
        await Assert.That(problem!.Errors.Keys).IsEquivalentTo(["email", "password"]);
        await Assert.That(problem.Errors["email"]).IsNotEmpty();
        await Assert.That(problem.Errors["password"]).IsNotEmpty();
    }
}
