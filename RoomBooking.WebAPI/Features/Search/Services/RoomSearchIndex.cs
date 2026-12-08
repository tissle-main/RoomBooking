using Meilisearch;

namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>The Meilisearch index of rooms and the errors that mean Meilisearch cannot be used right now.</summary>
public static class RoomSearchIndex
{
    public const string Name = "rooms";
    /// <summary>The most rooms one search returns.</summary>
    public const int MaxResults = 100;
    public const string IndexNotFoundCode = "index_not_found";

    /// <summary>Search by name with the default typo tolerance; filter by capacity and equipment.</summary>
    public static Settings Settings { get; } = new()
    {
        SearchableAttributes = [RoomSearchDocument.NameField],
        FilterableAttributes = [RoomSearchDocument.CapacityField, RoomSearchDocument.EquipmentField]
    };

    /// <summary>
    /// Meilisearch is down or unreachable, did not answer within the timeout, or has no room index (it was never built, or the
    /// server lost its data). A cancellation the caller asked for is not one of them.
    /// </summary>
    public static bool IsUnavailable(Exception exception, CancellationToken callerToken)
    {
        return exception switch
        {
            MeilisearchCommunicationError or MeilisearchTimeoutError or HttpRequestException or TimeoutException => true,
            OperationCanceledException => !callerToken.IsCancellationRequested,
            MeilisearchApiError apiError => apiError.Code == IndexNotFoundCode,
            _ => false
        };
    }
}
