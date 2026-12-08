using RoomBooking.ServiceDefaults;
using RoomBooking.WebAPI.Features.Search.Options;
using RoomBooking.WebAPI.Features.Search.Services;
using RoomBooking.WebAPI.Features.Search.SearchRooms;
using RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

namespace RoomBooking.WebAPI.Features.Search;

/// <summary>
/// Room search in Meilisearch. Only search depends on it: the Meilisearch health check is off, so <c>/health</c> and everything
/// else keep working while Meilisearch is down, and search answers <c>503</c>.
/// </summary>
public sealed class SearchFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<SearchOptions>()
            .BindConfiguration(SearchOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.AddMeilisearchClient(AppHostResources.Meilisearch, settings => settings.DisableHealthChecks = true);
        builder.Services.AddScoped<RoomSearchIndexer>();
        builder.Services.AddHostedService<RoomSearchIndexInitializer>();
    }
    public override void MapEndpoints(WebApplication app)
    {
        app.MapSearchRoomsEndpoint();
        app.MapRebuildRoomSearchIndexEndpoint();
    }
    #endregion
}
