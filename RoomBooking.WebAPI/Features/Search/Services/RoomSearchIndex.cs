using Meilisearch;

namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>The Meilisearch index of rooms and the errors that mean Meilisearch cannot be used right now.</summary>
public static class RoomSearchIndex
{
    public const string Name = "rooms";
    /// <summary>The most rooms one search returns.</summary>
    public const int MaxResults = 100;
    public const string IndexNotFoundCode = "index_not_found";
    /// <summary>
    /// Meilisearch rejected the filter. The filters built here are valid for an index with <see cref="Settings"/>, so this means
    /// the live index was built with older settings (for example, before <c>isFree</c> became filterable) and is waiting for a rebuild.
    /// </summary>
    public const string InvalidSearchFilterCode = "invalid_search_filter";

    public static IReadOnlyList<string> SearchableAttributes { get; } = [RoomSearchDocument.NameField];
    public static IReadOnlyList<string> FilterableAttributes { get; } =
        [RoomSearchDocument.CapacityField, RoomSearchDocument.EquipmentField, RoomSearchDocument.IsFreeField];

    /// <summary>Search by name with the default typo tolerance; filter by capacity, equipment and whether the room is free.</summary>
    public static Settings Settings { get; } = new()
    {
        SearchableAttributes = [.. SearchableAttributes],
        FilterableAttributes = [.. FilterableAttributes.Select(attribute => (FilterableAttribute)attribute)]
    };

    /// <summary>Whether the live index has the searchable and filterable attributes this version of the API expects.</summary>
    public static bool HasExpectedSettings(Settings live)
    {
        IEnumerable<string> filterable = (live.FilterableAttributes ?? []).Select(attribute => attribute?.Attribute ?? "");
        return SameSet(live.SearchableAttributes ?? [], SearchableAttributes) && SameSet(filterable, FilterableAttributes);
    }

    private static bool SameSet(IEnumerable<string> actual, IEnumerable<string> expected)
    {
        return actual.ToHashSet(StringComparer.Ordinal).SetEquals(expected);
    }

    /// <summary>
    /// Meilisearch is down or unreachable, did not answer within the timeout, has no room index (it was never built, or the
    /// server lost its data), or has an index with outdated settings that rejects the filter. A cancellation the caller asked for
    /// is not one of them.
    /// </summary>
    public static bool IsUnavailable(Exception exception, CancellationToken callerToken)
    {
        return exception switch
        {
            MeilisearchCommunicationError or MeilisearchTimeoutError or HttpRequestException or TimeoutException => true,
            OperationCanceledException => !callerToken.IsCancellationRequested,
            MeilisearchApiError apiError => apiError.Code is IndexNotFoundCode or InvalidSearchFilterCode,
            _ => false
        };
    }
}
