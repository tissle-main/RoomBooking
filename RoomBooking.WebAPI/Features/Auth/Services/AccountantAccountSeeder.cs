using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Options;

namespace RoomBooking.WebAPI.Features.Auth.Services;

/// <summary>
/// Makes sure the configured accountant account exists and has the <see cref="RoleNames.Accountant"/> role. It runs at every
/// startup and changes nothing when the account is already there; an existing account keeps its password, so a changed
/// <c>Accountant:Password</c> applies only to a new account.
/// </summary>
public sealed class AccountantAccountSeeder(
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

        UserEntity? user = await thisUserManager.FindByEmailAsync(options.Email!);
        if(user is null)
        {
            //Identity alone accepts some passwords the login endpoint rejects (AuthConstraints.PassRegex), such as ones with symbols;
            //such an account could never sign in, so the same rule is checked here.
            if(!Regex.IsMatch(options.Password!, AuthConstraints.PassRegex))
            {
                throw new InvalidOperationException(
                    $"Could not create the accountant account from '{AccountantAccountOptions.SectionName}': {AuthErrors.InvalidPasswordMessage}"
                );
            }
            user = new UserEntity { UserName = options.Email, Email = options.Email };
            EnsureSucceeded(await thisUserManager.CreateAsync(user, options.Password!), "create the accountant account");
            thisLogger.LogInformation("Created the accountant account {Email}.", options.Email);
        }

        if(!await thisUserManager.IsInRoleAsync(user, RoleNames.Accountant))
        {
            EnsureSucceeded(await thisUserManager.AddToRoleAsync(user, RoleNames.Accountant), "give the accountant role");
            thisLogger.LogInformation("Gave the {Role} role to {Email}.", RoleNames.Accountant, options.Email);
        }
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
