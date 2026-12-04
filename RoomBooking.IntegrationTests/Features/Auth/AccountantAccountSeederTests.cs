using System.Net;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Auth;
using RoomBooking.WebAPI.Features.Auth.Options;
using RoomBooking.WebAPI.Features.Auth.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.IntegrationTests.Features.Auth;

/// <summary>
/// Runs the startup seeder of the accountant account in the test process, against the test database and with the Web API's
/// account rules, then signs in through the Web API: the account it creates can open the payment export.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class AccountantAccountSeederTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Seed_ShouldCreateAccountantWhoCanSignInAndExport(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        AccountantAccountOptions options = new() { Email = TestUsers.UniqueEmail(), Password = TestUsers.ValidPassword };

        //Act
        await SeedAsync(options);

        //Assert
        UserEntity accountant = await GetUserAsync(options.Email!, cancellationToken);
        await thisApp.AuthenticateAsAsync(accountant, options.Password!, cancellationToken);
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(new DateOnly(2020, 1, 15), cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async ValueTask Seed_ShouldChangeNothing_WhenRunAgain(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        AccountantAccountOptions options = new() { Email = TestUsers.UniqueEmail(), Password = TestUsers.ValidPassword };
        await SeedAsync(options);

        //Act: every startup runs the seeder.
        await SeedAsync(options);

        //Assert
        (int users, int roles) = await CountAccountsAsync(cancellationToken);
        await Assert.That(users).IsEqualTo(1);
        await Assert.That(roles).IsEqualTo(1);
    }

    [Test]
    public async ValueTask Seed_ShouldGiveRoleAndKeepPassword_WhenUserAlreadyExists(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, string password) = await thisApp.AddUserAsync(cancellationToken);

        //Act
        await SeedAsync(new AccountantAccountOptions { Email = user.Email, Password = "Another1Password" });

        //Assert: the user signs in with the old password and is now an accountant.
        await thisApp.AuthenticateAsAsync(user, password, cancellationToken);
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(new DateOnly(2020, 1, 15), cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async ValueTask Seed_ShouldCreateNothing_WhenNotConfigured(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        await SeedAsync(new AccountantAccountOptions());

        //Assert
        (int users, int roles) = await CountAccountsAsync(cancellationToken);
        await Assert.That(users).IsEqualTo(0);
        await Assert.That(roles).IsEqualTo(0);
    }

    [Test]
    [Arguments(TestUsers.TooShortPassword)]
    [Arguments("Passw0rd!")] //Identity accepts it, the login rules (AuthConstraints.PassRegex) do not
    public async ValueTask Seed_ShouldFail_WhenPasswordBreaksLoginRules(string password, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        AccountantAccountOptions options = new() { Email = TestUsers.UniqueEmail(), Password = password };

        //Act, Assert: a misconfigured account stops the startup instead of leaving nobody able to sign in.
        await Assert.That(async () => await SeedAsync(options)).Throws<InvalidOperationException>();
        (int users, _) = await CountAccountsAsync(cancellationToken);
        await Assert.That(users).IsEqualTo(0);
    }

    /// <summary>Runs the seeder with the Web API's Identity setup (<see cref="IdentityServiceCollectionExtensions.AddRoomBookingIdentity"/>).</summary>
    private async ValueTask SeedAsync(AccountantAccountOptions options)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddScoped(_ => thisApp.CreateDbContext());
        services.AddRoomBookingIdentity();
        services.AddSingleton<IOptions<AccountantAccountOptions>>(MsOptions.Create(options));
        services.AddScoped<AccountantAccountSeeder>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountantAccountSeeder>().SeedAsync();
    }

    private async ValueTask<UserEntity> GetUserAsync(string email, CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.Users.AsNoTracking().SingleAsync(user => user.Email == email, cancellationToken));
    }

    private async ValueTask<(int Users, int AccountantRoles)> CountAccountsAsync(CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db => (
            await db.Users.CountAsync(cancellationToken),
            await db.UserRoles.CountAsync(role => role.RoleId == RoleEntityConfiguration.AccountantRoleId, cancellationToken)
        ));
    }
}
