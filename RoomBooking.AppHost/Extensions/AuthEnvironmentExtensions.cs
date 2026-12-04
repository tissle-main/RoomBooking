using System.Globalization;
using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;

namespace RoomBooking.AppHost.Extensions;

public static class AuthEnvironmentExtensions
{
    /// <summary>Forwards the configured <c>Jwt</c> and <c>RefreshToken</c> values to the Web API. Values that are not set are not forwarded.</summary>
    public static IResourceBuilder<DotnetProjectResource> WithAuthEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        AuthSettings settings
    )
    {
        if(!string.IsNullOrWhiteSpace(settings.JwtIssuer))
        {
            webApi.WithEnvironment("Jwt__Issuer", settings.JwtIssuer);
        }
        if(!string.IsNullOrWhiteSpace(settings.JwtAudience))
        {
            webApi.WithEnvironment("Jwt__Audience", settings.JwtAudience);
        }
        if(!string.IsNullOrWhiteSpace(settings.JwtKey))
        {
            webApi.WithEnvironment("Jwt__Key", settings.JwtKey);
        }
        if(settings.JwtExpireMinutes is int expireMinutes)
        {
            webApi.WithEnvironment("Jwt__ExpireMinutes", expireMinutes.ToString(CultureInfo.InvariantCulture));
        }
        if(settings.RefreshTokenExpireDays is int expireDays)
        {
            webApi.WithEnvironment("RefreshToken__ExpireDays", expireDays.ToString(CultureInfo.InvariantCulture));
        }

        return webApi;
    }
}
