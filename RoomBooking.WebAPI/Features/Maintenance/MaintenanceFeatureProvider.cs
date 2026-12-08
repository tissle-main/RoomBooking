using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;
using RoomBooking.WebAPI.Features.Maintenance.Options;
using RoomBooking.WebAPI.Features.Maintenance.Services;

namespace RoomBooking.WebAPI.Features.Maintenance;

public sealed class MaintenanceFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<MaintenanceOptions>()
            .BindConfiguration(MaintenanceOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        //RemoveAllResilienceHandlers is the documented way to opt one client out of the defaults, but is still marked experimental.
#pragma warning disable EXTEXP0001
        builder.Services.AddHttpClient<IMaintenanceClient, MaintenanceClient>((services, client) =>
            {
                MaintenanceOptions options = services.GetRequiredService<IOptions<MaintenanceOptions>>().Value;
                client.BaseAddress = new Uri(options.BaseUrl);
                client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            })
            //The service defaults give every client the standard resilience handler: a 10 s attempt timeout, retries and a 30 s
            //total timeout. Here they would hide Maintenance:TimeoutSeconds (a shorter attempt timeout, retries of a slow answer) or
            //stretch it, so this client has none of them: HttpClient.Timeout is its only limit and an import is never retried.
            .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
    }
    public override void MapEndpoints(WebApplication app)
    {
        app.MapImportMaintenanceEndpoint();
    }
    #endregion
}
