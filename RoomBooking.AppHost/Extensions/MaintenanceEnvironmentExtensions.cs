using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class MaintenanceEnvironmentExtensions
{
    public const string ImportCommandName = "import-maintenance";
    public const string ReloadMappingsCommandName = "reload-mappings";
    /// <summary>WireMock.Net's admin endpoint that drops every mapping and reads the static mapping files again.</summary>
    private const string ReloadMappingsPath = "/__admin/mappings/reset";
    /// <summary>The command's path is escaped as a whole (a <c>?</c> in it becomes <c>%3F</c>), so the query is added to the request.</summary>
    private const string ReloadMappingsQuery = "reloadStaticMappings=true";
    private const string ImportPath = "/api/maintenance/import";
    /// <summary>
    /// The static mappings of the maintenance service, next to this project. WireMock watches the folder, but Docker Desktop on Windows
    /// does not pass file change events into the container, so an edit is read only at start or by the reload-mappings command.
    /// </summary>
    private const string MappingsFolder = "WireMock/maintenance";

    /// <summary>
    /// The facilities team's maintenance service for local runs: a WireMock.Net server that answers <c>GET /maintenance-windows</c>
    /// from the JSON mappings in <c>WireMock/maintenance</c>. Tests replace the answer through its admin API. The
    /// <c>reload-mappings</c> command reads the files again after an edit, and drops any mapping added through the admin API.
    /// </summary>
    public static IResourceBuilder<WireMockServerResource> AddMaintenanceService(this IDistributedApplicationBuilder builder)
    {
        return builder.AddWireMock(AppHostResources.MaintenanceService)
            .WithMappingsPath(Path.Combine(builder.AppHostDirectory, MappingsFolder))
            .WithReadStaticMappings()
            .WithWatchStaticMappings()
            .WithHttpCommand(
                ReloadMappingsPath,
                "Reload mappings",
                commandName: ReloadMappingsCommandName,
                commandOptions: new HttpCommandOptions
                {
                    Method = HttpMethod.Post,
                    Description = "Reads the mapping files in WireMock/maintenance again, after they were edited.",
                    IconName = "ArrowClockwise",
                    PrepareRequest = context =>
                    {
                        context.Request.RequestUri = new UriBuilder(context.Request.RequestUri!) { Query = ReloadMappingsQuery }.Uri;
                        return Task.CompletedTask;
                    }
                }
            );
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
