using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Search.Options;

/// <summary>How long the Web API waits for Meilisearch. The server itself comes from the Aspire connection string.</summary>
public sealed class SearchOptions
{
    public const string SectionName = "Search";

    /// <summary>A search that takes longer counts as Meilisearch being unavailable (<c>503</c>).</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:05:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a rebuild waits for each Meilisearch task (creating the index, adding the rooms, the swap).</summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan TaskTimeout { get; set; } = TimeSpan.FromSeconds(60);
}
