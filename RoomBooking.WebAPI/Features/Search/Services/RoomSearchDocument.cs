using System.Text.Json.Serialization;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms.Dtos;

namespace RoomBooking.WebAPI.Features.Search.Services;

/// <summary>
/// A room as it is stored in the Meilisearch index. Equipment codes are stored as their names, so a filter reads
/// <c>equipment = "Camera"</c>. The names are fixed here instead of relying on the client's serializer settings.
/// </summary>
public sealed record class RoomSearchDocument(
    [property: JsonPropertyName(RoomSearchDocument.IdField)] string Id,
    [property: JsonPropertyName(RoomSearchDocument.NameField)] string Name,
    [property: JsonPropertyName(RoomSearchDocument.CapacityField)] int Capacity,
    [property: JsonPropertyName(RoomSearchDocument.EquipmentField)] string[] Equipment,
    [property: JsonPropertyName(RoomSearchDocument.IsFreeField)] bool IsFree
)
{
    public const string IdField = "id";
    public const string NameField = "name";
    public const string CapacityField = "capacity";
    public const string EquipmentField = "equipment";
    public const string IsFreeField = "isFree";

    public static RoomSearchDocument FromDto(RoomDto room)
    {
        return new RoomSearchDocument(
            room.Id.ToString(),
            room.Name,
            room.Capacity,
            room.Equipment.Select(code => code.ToString()).ToArray(),
            room.IsFree
        );
    }

    public RoomDto ToDto()
    {
        return new RoomDto
        {
            Id = Guid.Parse(Id),
            Name = Name,
            Capacity = Capacity,
            IsFree = IsFree,
            Equipment = Equipment.Select(Enum.Parse<RoomEquipmentCode>).Order().ToList()
        };
    }
}
