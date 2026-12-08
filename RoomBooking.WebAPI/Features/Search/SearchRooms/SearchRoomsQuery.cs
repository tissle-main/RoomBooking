using ErrorOr;
using Mediator;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms.Dtos;

namespace RoomBooking.WebAPI.Features.Search.SearchRooms;

/// <summary>
/// Rooms whose name matches <paramref name="Name"/> (a small typo is tolerated; empty matches every room), that seat at least
/// <paramref name="MinCapacity"/> people, have every equipment code of <paramref name="Equipment"/> and, when
/// <paramref name="IsFree"/> is given, are free (<c>true</c>) or paid (<c>false</c>).
/// </summary>
public sealed record class SearchRoomsQuery(string? Name, int? MinCapacity, string[]? Equipment, bool? IsFree = null) : IQuery<ErrorOr<RoomDto[]>>
{
    /// <summary>The equipment codes, once the validator has accepted them.</summary>
    public IEnumerable<RoomEquipmentCode> EquipmentCodes =>
        (Equipment ?? []).Select(code => Enum.Parse<RoomEquipmentCode>(code, ignoreCase: true));
}
