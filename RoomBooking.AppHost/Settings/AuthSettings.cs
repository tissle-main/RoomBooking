namespace RoomBooking.AppHost.Settings;

/// <summary>
/// JWT and refresh-token settings the AppHost forwards to the Web API. Empty by default: local runs keep them in the Web API
/// user secrets. <c>appsettings.Testing.json</c> sets test-only values, so the tests run from a clean clone (and in CI)
/// without any secrets.
/// </summary>
public sealed class AuthSettings
{
    public string? JwtIssuer { get; set; }
    public string? JwtAudience { get; set; }
    public string? JwtKey { get; set; }
    public int? JwtExpireMinutes { get; set; }
    public int? RefreshTokenExpireDays { get; set; }
}
