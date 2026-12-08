using Meilisearch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RoomBooking.Data;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Search.Options;

namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>
/// Rebuilds the room index from the database. The rooms go into a new temporary index, which then takes the place of
/// <see cref="RoomSearchIndex.Name"/> with one swap, so searches see either the old index or the complete new one: changed rooms are
/// updated, deleted rooms disappear and nothing is duplicated however often it runs. Each rebuild has a temporary index of its own,
/// so two rebuilds at once (two Web API instances starting together) do not touch each other's work; the last swap wins.
/// </summary>
public sealed class RoomSearchIndexer(
    AppDbContext thisDbContext,
    MeilisearchClient thisClient,
    IOptions<SearchOptions> thisOptions,
    ILogger<RoomSearchIndexer> thisLogger
)
{
    private const string TemporaryIndexPrefix = RoomSearchIndex.Name + "_tmp_";

    /// <summary>Rebuilds the index and returns how many rooms it holds.</summary>
    public async ValueTask<int> RebuildAsync(CancellationToken cancellationToken)
    {
        RoomDto[] rooms = await thisDbContext.Rooms.AsNoTracking().OrderBy(room => room.Id).Select(RoomDto.Projection).ToArrayAsync(cancellationToken);
        RoomSearchDocument[] documents = rooms.Select(RoomSearchDocument.FromDto).ToArray();

        string temporary = TemporaryIndexPrefix + Guid.NewGuid().ToString("N");
        try
        {
            await WaitAsync(await CallAsync(token => thisClient.CreateIndexAsync(temporary, RoomSearchDocument.IdField, token), cancellationToken), cancellationToken);
            Meilisearch.Index index = thisClient.Index(temporary);
            await WaitAsync(await CallAsync(token => index.UpdateSettingsAsync(RoomSearchIndex.Settings, token), cancellationToken), cancellationToken);
            if(documents.Length != 0)
            {
                await WaitAsync(await CallAsync(token => index.AddDocumentsAsync(documents, RoomSearchDocument.IdField, token), cancellationToken), cancellationToken);
            }
            await SwapIntoPlaceAsync(temporary, cancellationToken);
        }
        finally
        {
            //After a swap the temporary index holds the old rooms; after a failure, a partial copy. Either way it goes. A rename swap
            //leaves no temporary index, so this delete fails in Meilisearch, which is fine: nobody waits for it.
            await TryDeleteIndexAsync(temporary);
        }

        thisLogger.LogInformation("Rebuilt the room search index with {Count} rooms.", documents.Length);
        return documents.Length;
    }

    /// <summary>
    /// Whether the index exists and has <see cref="RoomSearchIndex.Settings"/>. An index built by an older version of the API (with
    /// other searchable or filterable attributes) is not current: its documents may also lack fields added since, so it is rebuilt,
    /// not only given new settings.
    /// </summary>
    public async ValueTask<bool> IndexIsCurrentAsync(CancellationToken cancellationToken)
    {
        try
        {
            Settings live = await CallAsync(token => thisClient.Index(RoomSearchIndex.Name).GetSettingsAsync(token), cancellationToken);
            return RoomSearchIndex.HasExpectedSettings(live);
        }
        catch(MeilisearchApiError error) when (error.Code == RoomSearchIndex.IndexNotFoundCode)
        {
            return false;
        }
    }

    public async ValueTask<bool> IndexExistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(token => thisClient.GetIndexAsync(RoomSearchIndex.Name, token), cancellationToken);
            return true;
        }
        catch(MeilisearchApiError error) when (error.Code == RoomSearchIndex.IndexNotFoundCode)
        {
            return false;
        }
    }

    /// <summary>
    /// Swaps the new index with the current one, or renames it when there is no current one yet. Another rebuild may create or
    /// replace the current index in between, so when the chosen kind of swap fails, the other one is tried once.
    /// </summary>
    private async ValueTask SwapIntoPlaceAsync(string temporary, CancellationToken cancellationToken)
    {
        bool rename = !await IndexExistsAsync(cancellationToken);
        TaskResource result = await SwapAsync(temporary, rename, cancellationToken);
        if(result.Status != TaskInfoStatus.Succeeded)
        {
            result = await SwapAsync(temporary, !rename, cancellationToken);
        }
        EnsureSucceeded(result);
    }

    private async ValueTask<TaskResource> SwapAsync(string temporary, bool rename, CancellationToken cancellationToken)
    {
        //A rename swap renames the first index to the second, which must not exist yet.
        IndexSwap swap = rename
            ? new(temporary, RoomSearchIndex.Name) { Rename = true }
            : new(RoomSearchIndex.Name, temporary);
        TaskInfo task = await CallAsync(token => thisClient.SwapIndexesAsync([swap], token), cancellationToken);
        return await WaitForTaskAsync(task, cancellationToken);
    }

    private async ValueTask WaitAsync(TaskInfo task, CancellationToken cancellationToken)
    {
        EnsureSucceeded(await WaitForTaskAsync(task, cancellationToken));
    }

    /// <summary>Polls the task until it ends. Each poll is a request, so the whole wait is capped by the task timeout plus one request.</summary>
    private async ValueTask<TaskResource> WaitForTaskAsync(TaskInfo task, CancellationToken cancellationToken)
    {
        SearchOptions options = thisOptions.Value;
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.TaskTimeout + options.RequestTimeout);
        return await thisClient.WaitForTaskAsync(task.TaskUid, options.TaskTimeout.TotalMilliseconds, cancellationToken: timeout.Token);
    }

    /// <summary>
    /// One request to Meilisearch, cancelled after <see cref="SearchOptions.RequestTimeout"/>. A stopped server behind Aspire's proxy
    /// may accept the connection and never answer, so without this a rebuild would hang for the client's 100-second timeout.
    /// </summary>
    private async ValueTask<T> CallAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(thisOptions.Value.RequestTimeout);
        return await call(timeout.Token);
    }

    private static void EnsureSucceeded(TaskResource task)
    {
        if(task.Status != TaskInfoStatus.Succeeded)
        {
            string error = task.Error is null ? "no details" : string.Join(", ", task.Error.Select(pair => $"{pair.Key}={pair.Value}"));
            throw new InvalidOperationException($"Meilisearch task {task.Uid} ({task.Type}) ended as {task.Status}: {error}");
        }
    }

    private async ValueTask TryDeleteIndexAsync(string index)
    {
        try
        {
            using CancellationTokenSource timeout = new(thisOptions.Value.RequestTimeout);
            await thisClient.DeleteIndexAsync(index, timeout.Token);
        }
        catch(Exception exception)
        {
            thisLogger.LogWarning(exception, "Could not delete the temporary search index {Index}.", index);
        }
    }
}
