namespace RoomBooking.AppHost.Settings;

public sealed class AdminSettings
{
    /// <summary>
    /// The email of the administrator account the Web API creates at startup. Without it no account is created, no password
    /// parameter is generated and the Web API's admin commands (such as rebuilding the search index) are not added.
    /// The password is the generated <c>admin-password</c> parameter.
    /// </summary>
    public string? Email { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email);
}
