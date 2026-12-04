namespace RoomBooking.AppHost.Settings;

public sealed class AccountantSettings
{
    /// <summary>
    /// The email of the accountant account the Web API creates at startup. Without it no account is created and no password
    /// parameter is generated. The password is the generated <c>accountant-password</c> parameter.
    /// </summary>
    public string? Email { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Email);
}
