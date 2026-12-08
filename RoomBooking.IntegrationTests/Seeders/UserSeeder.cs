using RoomBooking.Testing;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Roles;
using Microsoft.AspNetCore.Identity;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>Registers users through the Web API, so they are created the same way real users are.</summary>
public static class UserSeeder
{
    /// <summary>Registers one user and returns the stored entity with the password it was registered with.</summary>
    public static async ValueTask<(UserEntity User, string Password)> AddUserAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        return (await app.AddUsersAsync(1, cancellationToken))[0];
    }

    /// <summary>Registers <paramref name="count"/> users and returns them in registration order.</summary>
    public static async ValueTask<(UserEntity User, string Password)[]> AddUsersAsync(
        this AppFixture app,
        int count,
        CancellationToken cancellationToken
    )
    {
        List<RegisterUserCommand> commands = [];
        for(int index = 0; index < count; index++)
        {
            RegisterUserCommand command = TestCommands.RegisterUser();
            using HttpResponseMessage message = await app.HttpClient.SendRegisterUserAsync(command, cancellationToken);
            message.EnsureSuccessStatusCode();
            commands.Add(command);
        }

        string[] emails = commands.Select(command => command.Email).ToArray();
        UserEntity[] users = await app.ExecuteDbContextAsync(async db =>
            await db.Users.AsNoTracking().Where(user => emails.Contains(user.Email)).ToArrayAsync(cancellationToken));
        return commands
            .Select(command => (users.Single(user => user.Email == command.Email), command.Password))
            .ToArray();
    }

    /// <summary>Registers one user and makes <see cref="AppFixture.HttpClient"/> send that user's access token.</summary>
    public static async ValueTask<(UserEntity User, string Password)> AddUserAndLoginAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        (UserEntity user, string password) = await app.AddUserAsync(cancellationToken);
        await app.AuthenticateAsAsync(user, password, cancellationToken);
        return (user, password);
    }

    /// <summary>
    /// Registers a user with the <see cref="RoleNames.Accountant"/> role and makes <see cref="AppFixture.HttpClient"/> send that
    /// user's access token. The role is given before the login, because the token carries the roles the user had when it was issued.
    /// </summary>
    public static async ValueTask<(UserEntity User, string Password)> AddAccountantAndLoginAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        (UserEntity user, string password) = await app.AddUserAsync(cancellationToken);
        await app.AddToRoleAsync(user, RoleEntityConfiguration.AccountantRoleId, cancellationToken);
        await app.AuthenticateAsAsync(user, password, cancellationToken);
        return (user, password);
    }

    /// <summary>
    /// Registers a user with the <see cref="RoleNames.Admin"/> role and makes <see cref="AppFixture.HttpClient"/> send that user's
    /// access token.
    /// </summary>
    public static async ValueTask<(UserEntity User, string Password)> AddAdminAndLoginAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        (UserEntity user, string password) = await app.AddUserAsync(cancellationToken);
        await app.AddToRoleAsync(user, RoleEntityConfiguration.AdminRoleId, cancellationToken);
        await app.AuthenticateAsAsync(user, password, cancellationToken);
        return (user, password);
    }

    /// <summary>Gives <paramref name="user"/> a role created by the migrations, as an administrator would in the database.</summary>
    public static async ValueTask AddToRoleAsync(this AppFixture app, UserEntity user, Guid roleId, CancellationToken cancellationToken)
    {
        await app.ExecuteDbContextAsync(async db =>
        {
            await db.UserRoles.AddAsync(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = roleId }, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
    }

    /// <summary>Logs in and makes <see cref="AppFixture.HttpClient"/> send the returned access token.</summary>
    public static async ValueTask AuthenticateAsAsync(
        this AppFixture app,
        UserEntity user,
        string password,
        CancellationToken cancellationToken
    )
    {
        LoginUserCommand login = TestCommands.LoginUser(user.Email!, password);
        using HttpResponseMessage response = await app.HttpClient.SendLoginUserAsync(login, cancellationToken);
        response.EnsureSuccessStatusCode();

        LoginUserResponse? result = await response.Content.ReadFromJsonAsync<LoginUserResponse>(cancellationToken);
        await Assert.That(result).IsNotNull();
        app.HttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result!.AccessToken);
    }
}
