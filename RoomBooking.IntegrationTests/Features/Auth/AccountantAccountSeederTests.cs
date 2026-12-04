using System.Net;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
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
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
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
    public async ValueTask Seed_ShouldLeaveRegularUserUnchangedAndLogConflict_WhenEmailIsTaken(CancellationToken cancellationToken)
    {
        //Arrange: a regular user registered with the address before the accountant account was created.
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, string password) = await thisApp.AddUserAsync(cancellationToken);
        CapturingLoggerProvider logs = new();

        //Act
        await SeedAsync(new AccountantAccountOptions { Email = user.Email, Password = "Another1Password" }, logs);

        //Assert: the user keeps their password and gets no role; the conflict is reported.
        (int users, int roles) = await CountAccountsAsync(cancellationToken);
        await Assert.That(users).IsEqualTo(1);
        await Assert.That(roles).IsEqualTo(0);
        await thisApp.AuthenticateAsAsync(user, password, cancellationToken);
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(new DateOnly(2020, 1, 15), cancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        CapturingLoggerProvider.Entry[] errors = logs.Entries.Where(entry => entry.Level == LogLevel.Error).ToArray();
        await Assert.That(errors.Length).IsEqualTo(1);
        await Assert.That(errors[0].Message).Contains(user.Email!).And.Contains(user.Id.ToString());
    }

    [Test]
    public async ValueTask Seed_ShouldNotLogConflict_WhenAccountantAccountExists(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        AccountantAccountOptions options = new() { Email = TestUsers.UniqueEmail(), Password = TestUsers.ValidPassword };
        await SeedAsync(options);
        CapturingLoggerProvider logs = new();

        //Act
        await SeedAsync(options, logs);

        //Assert
        await Assert.That(logs.Entries.Any(entry => entry.Level >= LogLevel.Warning)).IsFalse();
    }

    /// <summary>The role is given in the same transaction that creates the account, so a failure leaves no account without it.</summary>
    [Test]
    public async ValueTask Seed_ShouldCreateNoAccount_WhenRoleCannotBeGiven(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        AccountantAccountOptions options = new() { Email = TestUsers.UniqueEmail(), Password = TestUsers.ValidPassword };

        //Act, Assert
        await Assert.That(async () => await SeedAsync(options, failUserUpdateAfterCreate: true)).Throws<InvalidOperationException>();
        (int users, int roles) = await CountAccountsAsync(cancellationToken);
        await Assert.That(users).IsEqualTo(0);
        await Assert.That(roles).IsEqualTo(0);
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
    /// <param name="logs">Receives the seeder's log entries.</param>
    /// <param name="failUserUpdateAfterCreate">
    /// Rejects every save of the user after the one that creates it, as a failure while giving the role would.
    /// </param>
    private async ValueTask SeedAsync(AccountantAccountOptions options, CapturingLoggerProvider? logs = null, bool failUserUpdateAfterCreate = false)
    {
        ServiceCollection services = new();
        services.AddLogging(logging =>
        {
            if(logs is not null)
            {
                logging.AddProvider(logs);
            }
        });
        services.AddScoped(_ => thisApp.CreateDbContext());
        IdentityBuilder identity = services.AddRoomBookingIdentity();
        if(failUserUpdateAfterCreate)
        {
            identity.AddUserValidator<FailAfterFirstValidationUserValidator>();
        }
        services.AddSingleton<IOptions<AccountantAccountOptions>>(MsOptions.Create(options));
        services.AddScoped<AccountantAccountSeeder>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountantAccountSeeder>().SeedAsync();
    }

    /// <summary>Accepts the user when it is created (the first validation) and rejects every later update, such as adding a role.</summary>
    private sealed class FailAfterFirstValidationUserValidator : IUserValidator<UserEntity>
    {
        private int validations;

        public Task<IdentityResult> ValidateAsync(UserManager<UserEntity> manager, UserEntity user)
        {
            return Task.FromResult(Interlocked.Increment(ref validations) == 1
                ? IdentityResult.Success
                : IdentityResult.Failed(new IdentityError { Code = "Test", Description = "Rejected by the test." }));
        }
    }

    /// <summary>Keeps every log entry written through it.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public sealed record class Entry(LogLevel Level, string Message);

        private readonly ConcurrentQueue<Entry> entries = new();
        public IReadOnlyCollection<Entry> Entries => entries.ToArray();

        public ILogger CreateLogger(string categoryName) => new Logger(entries);
        public void Dispose() { }

        private sealed class Logger(ConcurrentQueue<Entry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue(new Entry(logLevel, formatter(state, exception)));
            }
        }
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
