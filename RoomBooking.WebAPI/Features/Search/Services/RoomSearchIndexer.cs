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
            await WaitAsync(await thisClient.CreateIndexAsync(temporary, RoomSearchDocument.IdField, cancellationToken), cancellationToken);
            Meilisearch.Index index = thisClient.Index(temporary);
            await WaitAsync(await index.UpdateSettingsAsync(RoomSearchIndex.Settings, cancellationToken), cancellationToken);
            if(documents.Length != 0)
            {
                await WaitAsync(await index.AddDocumentsAsync(documents, RoomSearchDocument.IdField, cancellationToken), cancellationToken);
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

    public async ValueTask<bool> IndexExistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await thisClient.GetIndexAsync(RoomSearchIndex.Name, cancellationToken);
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
        IndexSwap swap = new(RoomSearchIndex.Name, temporary) { Rename = rename };
        TaskInfo task = await thisClient.SwapIndexesAsync([swap], cancellationToken);
        return await thisClient.WaitForTaskAsync(task.TaskUid, thisOptions.Value.TaskTimeout.TotalMilliseconds, cancellationToken: cancellationToken);
    }

    private async ValueTask WaitAsync(TaskInfo task, CancellationToken cancellationToken)
    {
        EnsureSucceeded(await thisClient.WaitForTaskAsync(task.TaskUid, thisOptions.Value.TaskTimeout.TotalMilliseconds, cancellationToken: cancellationToken));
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
