using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Rooms.Dtos;

public static class RoomEquipmentCodes
{
    /// <summary>
    /// The codes of <paramref name="equipment"/> in a stable order (the order of <see cref="RoomEquipmentCode"/>). Used by the
    /// <see cref="RoomDto"/> projection: EF Core loads the equipment rows and runs this on the client, as the last step of the query.
    /// </summary>
    public static List<RoomEquipmentCode> ToCodes(this IEnumerable<RoomEquipmentEntity> equipment)
    {
        return equipment.Select(item => item.Code).Order().ToList();
    }
}
