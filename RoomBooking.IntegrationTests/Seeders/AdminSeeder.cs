using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Testing;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Maintenance;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>
/// Administrators for the maintenance import.
/// <para>
/// TODO(RB-11): the Admin role is created by RB-11's migration. Until it is merged, the role is added here for the length of a
/// test and deleted when the returned lease is disposed, so no row is left for that migration to collide with (roles survive
/// <see cref="AppFixture.ResetAsync"/>). After RB-11, give the role with <c>AddToRoleAsync(user, RoleEntityConfiguration.AdminRoleId)</c>.
/// </para>
/// </summary>
public static class AdminSeeder
{
    public sealed record class Admin(UserEntity User, string Password, HttpClient HttpClient, IAsyncDisposable RoleLease) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            HttpClient.Dispose();
            await RoleLease.DisposeAsync();
        }
    }

    /// <summary>
    /// Registers a user with the Admin role and returns a Web API client of its own that sends the administrator's access token
    /// (the token carries the roles the user had at login).
    /// </summary>
    public static async ValueTask<Admin> AddAdminAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        (UserEntity user, string password) = await app.AddUserAsync(cancellationToken);
        RoleLease lease = await RoleLease.TakeAsync(app, MaintenanceRoles.Admin, cancellationToken);
        await app.AddToRoleAsync(user, lease.RoleId, cancellationToken);

        HttpClient client = app.CreateWebApiHttpClient(0);
        using HttpResponseMessage login = await client.SendLoginUserAsync(TestCommands.LoginUser(user.Email!, password), cancellationToken);
        login.EnsureSuccessStatusCode();
        LoginUserResponse result = (await login.Content.ReadFromJsonAsync<LoginUserResponse>(cancellationToken))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        return new Admin(user, password, client, lease);
    }

    private sealed class RoleLease(AppFixture thisApp, Guid roleId, bool created) : IAsyncDisposable
    {
        public Guid RoleId { get; } = roleId;

        public static async ValueTask<RoleLease> TakeAsync(AppFixture app, string roleName, CancellationToken cancellationToken)
        {
            string normalizedName = roleName.ToUpperInvariant();
            RoleEntity? existing = await app.ExecuteDbContextAsync(async db =>
                await db.Roles.AsNoTracking().FirstOrDefaultAsync(role => role.NormalizedName == normalizedName, cancellationToken));
            if(existing is not null)
            {
                return new RoleLease(app, existing.Id, created: false);
            }

            RoleEntity role = new() { Id = Guid.NewGuid(), Name = roleName, NormalizedName = normalizedName, ConcurrencyStamp = Guid.NewGuid().ToString() };
            await app.ExecuteDbContextAsync(async db =>
            {
                await db.Roles.AddAsync(role, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            });
            return new RoleLease(app, role.Id, created: true);
        }

        public async ValueTask DisposeAsync()
        {
            if(!created)
            {
                return;
            }
            //Deleting the role deletes its user assignments too; tokens already issued keep the role claim.
            await thisApp.ExecuteDbContextAsync(async db =>
            {
                await db.Roles.Where(role => role.Id == RoleId).ExecuteDeleteAsync(CancellationToken.None);
            });
        }
    }
}
