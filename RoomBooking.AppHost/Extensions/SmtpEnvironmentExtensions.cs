using System.Globalization;
using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;

namespace RoomBooking.AppHost.Extensions;

public static class SmtpEnvironmentExtensions
{
    public static IResourceBuilder<DotnetProjectResource> WithSmtpEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        SmtpSettings settings
    )
    {
        if(!string.IsNullOrWhiteSpace(settings.Host))
        {
            webApi.WithEnvironment("Email__Smtp__Host", settings.Host);
        }
        if(settings.Port is int port)
        {
            webApi.WithEnvironment("Email__Smtp__Port", port.ToString(CultureInfo.InvariantCulture));
        }
        if(!string.IsNullOrWhiteSpace(settings.From))
        {
            webApi.WithEnvironment("Email__Smtp__From", settings.From);
        }
        if(!string.IsNullOrWhiteSpace(settings.Username))
        {
            webApi.WithEnvironment("Email__Smtp__Username", settings.Username);
        }
        if(!string.IsNullOrWhiteSpace(settings.Password))
        {
            webApi.WithEnvironment("Email__Smtp__Password", settings.Password);
        }
        if(settings.EnableSsl is bool enableSsl)
        {
            webApi.WithEnvironment("Email__Smtp__EnableSsl", enableSsl.ToString());
        }

        return webApi;
    }

    public static IResourceBuilder<DotnetProjectResource> WithSupportEmailEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        SupportSettings settings
    )
    {
        if(!string.IsNullOrWhiteSpace(settings.Address))
        {
            webApi.WithEnvironment("Email__Support__Address", settings.Address);
        }

        return webApi;
    }
}
