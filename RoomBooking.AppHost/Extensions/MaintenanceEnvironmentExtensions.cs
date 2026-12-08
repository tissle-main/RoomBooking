using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.Logging;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class MaintenanceEnvironmentExtensions
{
    public const string ImportCommandName = "import-maintenance";
    public const string EmailArgument = "email";
    public const string PasswordArgument = "password";
    private const string LoginPath = "/api/auth/login";
    private const string ImportPath = "/api/maintenance/import";
    /// <summary>The static mappings of the maintenance service, next to this project; edits are picked up while it runs.</summary>
    private const string MappingsFolder = "WireMock/maintenance";

    /// <summary>
    /// The facilities team's maintenance service for local runs: a WireMock.Net server that answers <c>GET /maintenance-windows</c>
    /// from the JSON mappings in <c>WireMock/maintenance</c>. Tests replace the answer through its admin API.
    /// </summary>
    public static IResourceBuilder<WireMockServerResource> AddMaintenanceService(this IDistributedApplicationBuilder builder)
    {
        return builder.AddWireMock(AppHostResources.MaintenanceService)
            .WithMappingsPath(Path.Combine(builder.AppHostDirectory, MappingsFolder))
            .WithReadStaticMappings()
            .WithWatchStaticMappings();
    }

    /// <summary>
    /// Points the Web API at the maintenance service and adds the dashboard command that runs an import as an administrator.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithMaintenanceEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IResourceBuilder<WireMockServerResource> maintenanceService,
        MaintenanceSettings settings
    )
    {
        webApi.WithEnvironment("Maintenance__BaseUrl", maintenanceService.Resource.GetEndpoint());
        if(settings.TimeoutSeconds is int timeoutSeconds)
        {
            webApi.WithEnvironment("Maintenance__TimeoutSeconds", timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        webApi.WithImportMaintenanceCommand();
        return webApi;
    }

    /// <summary>
    /// A command of the Web API resource that calls <c>POST /api/maintenance/import</c>. The endpoint is for administrators only,
    /// so the command asks for an administrator's email and password, logs in with them and sends the import with that token;
    /// the AppHost keeps no administrator credentials of its own.
    /// </summary>
    private static IResourceBuilder<DotnetProjectResource> WithImportMaintenanceCommand(this IResourceBuilder<DotnetProjectResource> webApi)
    {
        EndpointReference endpoint = webApi.GetEndpoint("http");
        return webApi.WithCommand(
            ImportCommandName,
            "Import maintenance windows",
            context => ImportAsync(endpoint, context),
            new CommandOptions
            {
                Description = "Replaces the stored maintenance windows with the full list from the maintenance service.",
                IconName = "WrenchScrewdriver",
                Arguments =
                [
                    new InteractionInput { Name = EmailArgument, Label = "Administrator email", InputType = InputType.Text, Required = true },
                    new InteractionInput { Name = PasswordArgument, Label = "Password", InputType = InputType.SecretText, Required = true }
                ]
            }
        );
    }

    private static async Task<ExecuteCommandResult> ImportAsync(EndpointReference endpoint, ExecuteCommandContext context)
    {
        string? email = context.Arguments.GetString(EmailArgument);
        string? password = context.Arguments.GetString(PasswordArgument);
        if(string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return CommandResults.Failure("An administrator email and password are required.");
        }

        using HttpClient client = new() { BaseAddress = new Uri(endpoint.Url), Timeout = TimeSpan.FromMinutes(2) };
        using HttpResponseMessage login = await client.PostAsJsonAsync(LoginPath, new { email, password }, context.CancellationToken);
        if(!login.IsSuccessStatusCode)
        {
            return CommandResults.Failure($"Login failed ({(int)login.StatusCode}).");
        }
        using JsonDocument loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync(context.CancellationToken));
        string? accessToken = loginBody.RootElement.TryGetProperty("accessToken", out JsonElement token) ? token.GetString() : null;
        if(string.IsNullOrEmpty(accessToken))
        {
            return CommandResults.Failure("Login returned no access token.");
        }

        using HttpRequestMessage request = new(HttpMethod.Post, ImportPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage response = await client.SendAsync(request, context.CancellationToken);
        string body = await response.Content.ReadAsStringAsync(context.CancellationToken);
        context.Logger.LogInformation("Maintenance import answered {StatusCode}: {Body}", (int)response.StatusCode, body);
        return response.IsSuccessStatusCode
            ? CommandResults.Success($"Imported: {body}")
            : CommandResults.Failure($"Import failed ({(int)response.StatusCode}): {body}");
    }
}
