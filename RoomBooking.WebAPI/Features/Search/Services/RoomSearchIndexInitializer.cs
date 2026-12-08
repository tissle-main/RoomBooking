namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>
/// Builds the room index after startup when Meilisearch has none (a new or emptied server) or when the live index has other
/// settings than this version of the API expects (it was built before a field became searchable or filterable, such as
/// <c>isFree</c>). The Web API does not wait for Meilisearch, so this runs in the background and retries, with growing pauses,
/// until Meilisearch answers. A current index is left alone: after rooms change, an administrator rebuilds it.
/// </summary>
public sealed class RoomSearchIndexInitializer(IServiceScopeFactory thisScopeFactory, ILogger<RoomSearchIndexInitializer> thisLogger) : BackgroundService
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan delay = FirstRetryDelay;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = thisScopeFactory.CreateAsyncScope();
                RoomSearchIndexer indexer = scope.ServiceProvider.GetRequiredService<RoomSearchIndexer>();
                if(await indexer.IndexIsCurrentAsync(stoppingToken))
                {
                    thisLogger.LogInformation("The room search index exists and has the expected settings; it is not rebuilt at startup.");
                    return;
                }
                await indexer.RebuildAsync(stoppingToken);
                return;
            }
            catch(OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch(Exception exception)
            {
                //An exception that leaves a BackgroundService stops the whole host, and search must never take the API down.
                thisLogger.LogWarning(exception, "Could not check or build the room search index; retrying in {Delay}.", delay);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch(OperationCanceledException)
            {
                return;
            }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRetryDelay.Ticks));
        }
    }
}
