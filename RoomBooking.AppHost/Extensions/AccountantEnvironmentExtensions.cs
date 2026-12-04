using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class AccountantEnvironmentExtensions
{
    /// <summary>
    /// Gives the Web API an accountant account to create at startup: the email from settings and a password generated once and
    /// kept in the AppHost user secrets (<c>Parameters:accountant-password</c>). Does nothing when no email is configured.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithAccountantEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IDistributedApplicationBuilder builder,
        AccountantSettings settings
    )
    {
        if(!settings.IsConfigured)
        {
            return webApi;
        }

        //Every Web API instance gets the same password, so the parameter is added once and reused.
        ParameterResource? existing = builder.Resources.OfType<ParameterResource>()
            .FirstOrDefault(resource => resource.Name == AppHostResources.AccountantPassword);
        //Letters and digits only, with at least one of each kind, so it meets the login rules (AuthConstraints.PassRegex).
        IResourceBuilder<ParameterResource> password = existing is not null
            ? builder.CreateResourceBuilder(existing)
            : builder.AddParameter(
                AppHostResources.AccountantPassword,
                new GenerateParameterDefault { MinLength = 20, Special = false, MinLower = 1, MinUpper = 1, MinNumeric = 1 },
                secret: true,
                persist: true
            );
        webApi.WithEnvironment("Accountant__Email", settings.Email);
        webApi.WithEnvironment("Accountant__Password", password);
        return webApi;
    }
}
