using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Options;

namespace RoomBooking.WebAPI.Features.Auth.Services;

/// <summary>
/// Creates the configured account with the role <see cref="RoleName"/>. It runs at every startup.
/// <para>
/// The role is given only to the account this seeder creates, together with it in one transaction, so the account never exists
/// without its role. An existing account with the configured email is never changed: if it already has the role, it is the
/// account from an earlier startup; if it does not, the email belongs to a regular user, who keeps their rights, and the
/// conflict is logged as an error. An existing account also keeps its password, so a changed password applies only to a new account.
/// </para>
/// </summary>
public abstract class RoleAccountSeeder<TOptions>(
    AppDbContext thisDbContext,
    UserManager<UserEntity> thisUserManager,
    IOptions<TOptions> thisOptions,
    ILogger thisLogger
)
    where TOptions : RoleAccountOptions
{
    /// <summary>The role the created account gets.</summary>
    protected abstract string RoleName { get; }
    /// <summary>The configuration section of the options, for messages.</summary>
    protected abstract string SectionName { get; }
    /// <summary>Who the account is for, in messages: <c>accountant</c>, <c>administrator</c>.</summary>
    protected abstract string AccountKind { get; }

    public async ValueTask SeedAsync()
    {
        TOptions options = thisOptions.Value;
        if(!options.IsConfigured)
        {
            thisLogger.LogInformation(
                "No {Kind} account is configured ('{Section}:Email' and '{Section}:Password').", AccountKind, SectionName, SectionName
            );
            return;
        }

        UserEntity? existing = await thisUserManager.FindByEmailAsync(options.Email!);
        if(existing is null)
        {
            await CreateAsync(options);
            return;
        }

        if(!await thisUserManager.IsInRoleAsync(existing, RoleName))
        {
            thisLogger.LogError(
                "The {Kind} email {Email} from '{Section}:Email' belongs to an existing account {UserId} that does not have the {Role} role. " +
                "It was not created for the {Kind}, so its rights were left unchanged and no {Kind} account exists. " +
                "Configure another email for the {Kind}, or give the role to this account yourself if it is the {Kind}'s.",
                AccountKind, options.Email, SectionName, existing.Id, RoleName, AccountKind, AccountKind, AccountKind, AccountKind
            );
        }
    }

    private async ValueTask CreateAsync(TOptions options)
    {
        //Identity alone accepts some passwords the login endpoint rejects (AuthConstraints.PassRegex), such as ones with symbols;
        //such an account could never sign in, so the same rule is checked here.
        if(!Regex.IsMatch(options.Password!, AuthConstraints.PassRegex))
        {
            throw new InvalidOperationException(
                $"Could not create the {AccountKind} account from '{SectionName}': {AuthErrors.InvalidPasswordMessage}"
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
            EnsureSucceeded(await thisUserManager.CreateAsync(user, options.Password!), $"create the {AccountKind} account");
            EnsureSucceeded(await thisUserManager.AddToRoleAsync(user, RoleName), $"give the {RoleName} role");
            await transaction.CommitAsync();
        });
        thisLogger.LogInformation("Created the {Kind} account {Email} with the {Role} role.", AccountKind, options.Email, RoleName);
    }

    /// <summary>A configured account that cannot be created (for example, a password that breaks the rules) stops the startup.</summary>
    private void EnsureSucceeded(IdentityResult result, string action)
    {
        if(!result.Succeeded)
        {
            string errors = string.Join(" ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"Could not {action} from '{SectionName}': {errors}");
        }
    }
}
