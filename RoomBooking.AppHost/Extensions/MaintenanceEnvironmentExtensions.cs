using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class MaintenanceEnvironmentExtensions
{
    public const string ImportCommandName = "import-maintenance";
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
    /// Points the Web API at the maintenance service. With an administrator configured, also adds the import command, which signs in
    /// as that administrator and calls <c>POST /api/maintenance/import</c>, the same way the search index rebuild command does.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithMaintenanceEnvironment(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IDistributedApplicationBuilder builder,
        IResourceBuilder<WireMockServerResource> maintenanceService,
        MaintenanceSettings settings,
        AdminSettings admin
    )
    {
        webApi.WithEnvironment("Maintenance__BaseUrl", maintenanceService.Resource.GetEndpoint());
        if(settings.TimeoutSeconds is int timeoutSeconds)
        {
            webApi.WithEnvironment("Maintenance__TimeoutSeconds", timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return webApi.WithAdminHttpCommand(
            builder,
            admin,
            ImportPath,
            "Import maintenance windows",
            ImportCommandName,
            new HttpCommandOptions
            {
                Method = HttpMethod.Post,
                Description = "Replaces the stored maintenance windows with the full list from the maintenance service.",
                IconName = "WrenchScrewdriver",
                GetCommandResult = GetImportResultAsync
            }
        );
    }

    /// <summary>Shows the import's answer (counts and conflicting bookings, or the reason it was rejected) in the dashboard.</summary>
    private static async Task<ExecuteCommandResult> GetImportResultAsync(HttpCommandResultContext context)
    {
        string body = await context.Response.Content.ReadAsStringAsync(context.CancellationToken);
        return context.Response.IsSuccessStatusCode
            ? CommandResults.Success($"Imported: {body}")
            : CommandResults.Failure($"Import failed ({(int)context.Response.StatusCode}): {body}");
    }
}
