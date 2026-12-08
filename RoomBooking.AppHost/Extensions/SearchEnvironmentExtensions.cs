using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class SearchEnvironmentExtensions
{
    /// <summary>The Web API's endpoint that rebuilds the room search index (admin only).</summary>
    public const string RebuildPath = "/api/search/rooms/rebuild";
    public const string RebuildCommandName = "rebuild-search-index";

    /// <summary>
    /// Adds the Meilisearch server of the room search. Its master key is generated once and kept in the AppHost user secrets
    /// (<c>Parameters:meilisearch-master-key</c>).
    /// </summary>
    public static IResourceBuilder<MeilisearchResource> AddRoomSearch(this IDistributedApplicationBuilder builder, SearchSettings settings)
    {
        IResourceBuilder<ParameterResource> masterKey = builder.AddParameter(
            AppHostResources.MeilisearchMasterKey,
            new GenerateParameterDefault { MinLength = 32, Special = false },
            secret: true,
            persist: true
        );
        IResourceBuilder<MeilisearchResource> meilisearch = builder.AddMeilisearch(AppHostResources.Meilisearch, masterKey);
        if(settings.Persistent)
        {
            meilisearch.WithLifetime(ContainerLifetime.Persistent).WithDataVolume();
        }
        return meilisearch;
    }

    /// <summary>
    /// Connects the Web API to Meilisearch without waiting for it: the API starts, and serves everything but search, while
    /// Meilisearch is down. With an administrator configured, also adds the <c>rebuild-search-index</c> command, which signs in as the
    /// administrator and calls <see cref="RebuildPath"/>.
    /// </summary>
    public static IResourceBuilder<DotnetProjectResource> WithRoomSearch(
        this IResourceBuilder<DotnetProjectResource> webApi,
        IDistributedApplicationBuilder builder,
        IResourceBuilder<MeilisearchResource> meilisearch,
        AdminSettings admin
    )
    {
        webApi.WithReference(meilisearch);
        return webApi.WithAdminHttpCommand(
            builder,
            admin,
            RebuildPath,
            "Rebuild search index",
            RebuildCommandName,
            new HttpCommandOptions
            {
                Method = HttpMethod.Post,
                Description = "Reads every room from the database and atomically replaces the Meilisearch room index.",
                IconName = "ArrowSync"
            }
        );
    }
}
