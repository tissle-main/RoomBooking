namespace RoomBooking.Data.Entities.Rooms;

/// <summary>One piece of equipment of a room. A room has each code at most once (the key is <c>(RoomId, Code)</c>).</summary>
public sealed class RoomEquipmentEntity
{
    //Value properties
    public Guid RoomId { get; set; }
    public RoomEquipmentCode Code { get; set; }

    //Navigation properties
    public RoomEntity? Room { get; set; }
}
