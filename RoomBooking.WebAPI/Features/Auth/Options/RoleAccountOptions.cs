using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Auth.Options;

/// <summary>
/// An account with a role that the Web API creates at startup (see <see cref="Services.RoleAccountSeeder{TOptions}"/>), so someone
/// can sign in with that role without editing the database. Both values are optional: without them no account is created.
/// The AppHost sets them for local runs.
/// </summary>
public abstract class RoleAccountOptions
{
    [EmailAddress]
    public string? Email { get; set; }

    public string? Password { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(Password);
}
