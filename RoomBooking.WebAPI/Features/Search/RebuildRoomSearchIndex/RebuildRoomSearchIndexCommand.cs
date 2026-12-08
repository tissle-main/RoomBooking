using ErrorOr;
using Mediator;

namespace RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

public sealed record class RebuildRoomSearchIndexCommand : ICommand<ErrorOr<RebuildRoomSearchIndexResponse>>;
