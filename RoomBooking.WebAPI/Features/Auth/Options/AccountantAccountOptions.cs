using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Auth.Options;

/// <summary>
/// The accountant account the Web API creates at startup, so someone can sign in with the <c>Accountant</c> role without editing
/// the database. Both values are optional: without them no account is created. The AppHost sets them for local runs.
/// </summary>
public sealed class AccountantAccountOptions
{
    public const string SectionName = "Accountant";

    [EmailAddress]
    public string? Email { get; set; }

    public string? Password { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(Password);
}
