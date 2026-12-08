namespace RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

/// <summary>The index now holds exactly <paramref name="Rooms"/> rooms: every room of the database.</summary>
public sealed record class RebuildRoomSearchIndexResponse(int Rooms);
