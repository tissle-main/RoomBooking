using Facet;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Rooms.Dtos;

[Facet(
    sourceType: typeof(RoomEntity),
    exclude: [
        nameof(RoomEntity.Bookings),
        nameof(RoomEntity.Equipment)
    ]
)]
public sealed partial class RoomDto
{
    /// <summary>The room's equipment codes in a stable order (the order of <see cref="RoomEquipmentCode"/>).</summary>
    [MapFrom("Equipment.ToCodes()")]
    public List<RoomEquipmentCode> Equipment { get; set; } = [];
}
