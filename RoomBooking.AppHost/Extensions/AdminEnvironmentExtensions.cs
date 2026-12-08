using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class AdminEnvironmentExtensions
{
    private const string LoginPath = "/api/auth/login";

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

    /// <summary>
    /// Adds an HTTP command of the Web API resource that signs in as the configured administrator and sends the request with that
    /// token, so the dashboard asks for nothing. Does nothing when no administrator is configured.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithAdminHttpCommand(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IDistributedApplicationBuilder builder,
        AdminSettings settings,
        string path,
        string displayName,
        string commandName,
        HttpCommandOptions options
    )
    {
        if(GetAdminPassword(builder, settings) is not { } password)
        {
            return webApi;
        }
        Func<HttpCommandRequestContext, Task>? prepareRequest = options.PrepareRequest;
        options.PrepareRequest = async context =>
        {
            string accessToken = await SignInAsync(context, settings.Email!, password.Resource);
            context.Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if(prepareRequest is not null)
            {
                await prepareRequest(context);
            }
        };
        return webApi.WithHttpCommand(path, displayName, commandName: commandName, commandOptions: options);
    }

    /// <summary>Signs in through the Web API's login endpoint and returns the access token.</summary>
    private static async Task<string> SignInAsync(HttpCommandRequestContext context, string email, ParameterResource password)
    {
        string? passwordValue = await password.GetValueAsync(context.CancellationToken);
        Uri baseAddress = new(context.Endpoint.Url);
        using HttpResponseMessage response = await context.HttpClient.PostAsJsonAsync(
            new Uri(baseAddress, LoginPath),
            new { email, password = passwordValue },
            context.CancellationToken
        );
        if(!response.IsSuccessStatusCode)
        {
            string body = await response.Content.ReadAsStringAsync(context.CancellationToken);
            throw new InvalidOperationException($"Signing in as the administrator failed: {(int)response.StatusCode} {body}");
        }
        LoginResponse? login = await response.Content.ReadFromJsonAsync<LoginResponse>(context.CancellationToken);
        return login?.AccessToken ?? throw new InvalidOperationException("The login response has no access token.");
    }

    private sealed record class LoginResponse(string AccessToken);
}