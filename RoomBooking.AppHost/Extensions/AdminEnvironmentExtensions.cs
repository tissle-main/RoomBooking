using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class AdminEnvironmentExtensions
{
    /// <summary>
    /// Gives the Web API an administrator account to create at startup: the email from settings and a password generated once and
    /// kept in the AppHost user secrets (<c>Parameters:admin-password</c>). Does nothing when no email is configured.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithAdminEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IDistributedApplicationBuilder builder,
        AdminSettings settings
    )
    {
        if(GetAdminPassword(builder, settings) is not { } password)
        {
            return webApi;
        }
        webApi.WithEnvironment("Admin__Email", settings.Email);
        webApi.WithEnvironment("Admin__Password", password);
        return webApi;
    }

    /// <summary>
    /// The administrator password parameter, added once and shared by every Web API instance; <c>null</c> when no administrator is
    /// configured.
    /// </summary>
    public static IResourceBuilder<ParameterResource>? GetAdminPassword(IDistributedApplicationBuilder builder, AdminSettings settings)
    {
        if(!settings.IsConfigured)
        {
            return null;
        }
        ParameterResource? existing = builder.Resources.OfType<ParameterResource>()
            .FirstOrDefault(resource => resource.Name == AppHostResources.AdminPassword);
        //Letters and digits only, with at least one of each kind, so it meets the login rules (AuthConstraints.PassRegex).
        return existing is not null
            ? builder.CreateResourceBuilder(existing)
            : builder.AddParameter(
                AppHostResources.AdminPassword,
                new GenerateParameterDefault { MinLength = 20, Special = false, MinLower = 1, MinUpper = 1, MinNumeric = 1 },
                secret: true,
                persist: true
            );
    }
}
