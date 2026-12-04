using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Options;

namespace RoomBooking.WebAPI.Features.Auth.Services;

/// <summary>
/// Creates the configured accountant account with the <see cref="RoleNames.Accountant"/> role. It runs at every startup.
/// <para>
/// The role is given only to the account this seeder creates, together with it in one transaction, so the account never exists
/// without its role. An existing account with the configured email is never changed: if it already has the role, it is the
/// accountant account from an earlier startup; if it does not, the email belongs to a regular user, who keeps their rights, and the
/// conflict is logged as an error. An existing account also keeps its password, so a changed <c>Accountant:Password</c> applies
/// only to a new account.
/// </para>
/// </summary>
public sealed class AccountantAccountSeeder(
    AppDbContext thisDbContext,
    UserManager<UserEntity> thisUserManager,
    IOptions<AccountantAccountOptions> thisOptions,
    ILogger<AccountantAccountSeeder> thisLogger
)
{
    public async ValueTask SeedAsync()
    {
        AccountantAccountOptions options = thisOptions.Value;
        if(!options.IsConfigured)
        {
            thisLogger.LogInformation(
                "No accountant account is configured ('{Section}:Email' and '{Section}:Password').",
                AccountantAccountOptions.SectionName, AccountantAccountOptions.SectionName
            );
            return;
        }

        UserEntity? existing = await thisUserManager.FindByEmailAsync(options.Email!);
        if(existing is null)
        {
            await CreateAsync(options);
            return;
        }

        if(!await thisUserManager.IsInRoleAsync(existing, RoleNames.Accountant))
        {
            thisLogger.LogError(
                "The accountant email {Email} from '{Section}:Email' belongs to an existing account {UserId} that does not have the {Role} role. " +
                "It was not created for the accountant, so its rights were left unchanged and no accountant account exists. " +
                "Configure another email for the accountant, or give the role to this account yourself if it is the accountant's.",
                options.Email, AccountantAccountOptions.SectionName, existing.Id, RoleNames.Accountant
            );
        }
    }

    private async ValueTask CreateAsync(AccountantAccountOptions options)
    {
        //Identity alone accepts some passwords the login endpoint rejects (AuthConstraints.PassRegex), such as ones with symbols;
        //such an account could never sign in, so the same rule is checked here.
        if(!Regex.IsMatch(options.Password!, AuthConstraints.PassRegex))
        {
            throw new InvalidOperationException(
                $"Could not create the accountant account from '{AccountantAccountOptions.SectionName}': {AuthErrors.InvalidPasswordMessage}"
            );
        }

        //The context retries on transient errors, and a retrying context runs a transaction only inside its execution strategy: a retry
        //repeats the whole transaction, so each attempt starts from an empty change tracker and a new user.
        IExecutionStrategy strategy = thisDbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            thisDbContext.ChangeTracker.Clear();
            await using IDbContextTransaction transaction = await thisDbContext.Database.BeginTransactionAsync();
            UserEntity user = new() { UserName = options.Email, Email = options.Email };
            EnsureSucceeded(await thisUserManager.CreateAsync(user, options.Password!), "create the accountant account");
            EnsureSucceeded(await thisUserManager.AddToRoleAsync(user, RoleNames.Accountant), "give the accountant role");
            await transaction.CommitAsync();
        });
        thisLogger.LogInformation("Created the accountant account {Email} with the {Role} role.", options.Email, RoleNames.Accountant);
    }

    /// <summary>A configured account that cannot be created (for example, a password that breaks the rules) stops the startup.</summary>
    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if(!result.Succeeded)
        {
            string errors = string.Join(" ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not {action} from '{AccountantAccountOptions.SectionName}': {errors}");
        }
    }
}
