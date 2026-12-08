using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Testing;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>Administrators for the maintenance import, each with a Web API client of its own.</summary>
public static class AdminSeeder
{
    public sealed record class Admin(UserEntity User, string Password, HttpClient HttpClient) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            HttpClient.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Registers a user with the <see cref="RoleNames.Admin"/> role (created by the migrations) and returns a Web API client of its
    /// own that sends the administrator's access token (the token carries the roles the user had at login).
    /// </summary>
    public static async ValueTask<Admin> AddAdminAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        (UserEntity user, string password) = await app.AddUserAsync(cancellationToken);
        await app.AddToRoleAsync(user, RoleEntityConfiguration.AdminRoleId, cancellationToken);

        HttpClient client = app.CreateWebApiHttpClient(0);
        using HttpResponseMessage login = await client.SendLoginUserAsync(TestCommands.LoginUser(user.Email!, password), cancellationToken);
        login.EnsureSuccessStatusCode();
        LoginUserResponse result = (await login.Content.ReadFromJsonAsync<LoginUserResponse>(cancellationToken))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        return new Admin(user, password, client);
    }
}
