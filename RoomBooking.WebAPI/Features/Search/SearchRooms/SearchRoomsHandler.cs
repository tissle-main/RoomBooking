using ErrorOr;
using Mediator;
using Meilisearch;
using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Search.Options;
using RoomBooking.WebAPI.Features.Search.Services;

namespace RoomBooking.WebAPI.Features.Search.SearchRooms;

/// <summary>
/// Searches the Meilisearch room index, not the database: results are as fresh as the last rebuild. When Meilisearch cannot answer,
/// the search fails with <see cref="SearchErrors.Unavailable"/> and nothing else in the API is affected.
/// </summary>
public sealed class SearchRoomsHandler(
    MeilisearchClient thisClient,
    IOptions<SearchOptions> thisOptions,
    ILogger<SearchRoomsHandler> thisLogger
) : IQueryHandler<SearchRoomsQuery, ErrorOr<RoomDto[]>>
{
    #region IQueryHandler<SearchRoomsQuery, ErrorOr<RoomDto[]>>
    public async ValueTask<ErrorOr<RoomDto[]>> Handle(SearchRoomsQuery query, CancellationToken cancellationToken)
    {
        SearchQuery search = new()
        {
            Filter = RoomSearchFilter.Build(query.MinCapacity, query.EquipmentCodes, query.IsFree),
            Limit = RoomSearchIndex.MaxResults
        };
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(thisOptions.Value.RequestTimeout);
            ISearchable<RoomSearchDocument> result = await thisClient.Index(RoomSearchIndex.Name)
                .SearchAsync<RoomSearchDocument>(query.Name?.Trim() ?? "", search, timeout.Token);
            return result.Hits.Select(document => document.ToDto()).ToArray();
        }
        catch(Exception exception) when (RoomSearchIndex.IsUnavailable(exception, cancellationToken))
        {
            thisLogger.LogWarning(exception, "Room search is unavailable: {Message}", exception.Message);
            return SearchErrors.Unavailable();
        }
    }
    #endregion
}
