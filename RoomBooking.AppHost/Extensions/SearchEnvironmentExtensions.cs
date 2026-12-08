using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Extensions;

public static class SearchEnvironmentExtensions
{
    /// <summary>The Web API's endpoint that rebuilds the room search index (admin only).</summary>
    public const string RebuildPath = "/api/search/rooms/rebuild";
    public const string RebuildCommandName = "rebuild-search-index";
    private const string LoginPath = "/api/auth/login";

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
        if(AdminEnvironmentExtensions.GetAdminPassword(builder, admin) is not { } password)
        {
            return webApi;
        }

        webApi.WithHttpCommand(
            RebuildPath,
            "Rebuild search index",
            commandName: RebuildCommandName,
            commandOptions: new HttpCommandOptions
            {
                Method = HttpMethod.Post,
                Description = "Reads every room from the database and atomically replaces the Meilisearch room index.",
                IconName = "ArrowSync",
                PrepareRequest = async context =>
                {
                    string accessToken = await SignInAsync(context, admin.Email!, password.Resource);
                    context.Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                }
            }
        );
        return webApi;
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
