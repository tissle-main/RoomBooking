using ErrorOr;
using Mediator;
using RoomBooking.WebAPI.Features.Search.Services;

namespace RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

public sealed class RebuildRoomSearchIndexHandler(
    RoomSearchIndexer thisIndexer,
    ILogger<RebuildRoomSearchIndexHandler> thisLogger
) : ICommandHandler<RebuildRoomSearchIndexCommand, ErrorOr<RebuildRoomSearchIndexResponse>>
{
    #region ICommandHandler<RebuildRoomSearchIndexCommand, ErrorOr<RebuildRoomSearchIndexResponse>>
    public async ValueTask<ErrorOr<RebuildRoomSearchIndexResponse>> Handle(RebuildRoomSearchIndexCommand command, CancellationToken cancellationToken)
    {
        try
        {
            return new RebuildRoomSearchIndexResponse(await thisIndexer.RebuildAsync(cancellationToken));
        }
        catch(Exception exception) when (RoomSearchIndex.IsUnavailable(exception, cancellationToken))
        {
            thisLogger.LogWarning(exception, "Could not rebuild the room search index: {Message}", exception.Message);
            return SearchErrors.Unavailable();
        }
    }
    #endregion
}
