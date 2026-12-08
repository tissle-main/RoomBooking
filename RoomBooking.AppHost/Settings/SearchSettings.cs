namespace RoomBooking.AppHost.Settings;

public sealed class SearchSettings
{
    /// <summary>
    /// Keeps the Meilisearch container and its data volume between AppHost runs. Tests turn it off, so every run starts from an
    /// empty Meilisearch and stopping it in a test affects only that run.
    /// </summary>
    public bool Persistent { get; set; } = true;
}
