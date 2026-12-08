using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.Data.Entities.Rooms;

public sealed class RoomEntity
{
    //Value properties
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public bool IsFree { get; set; }
    /// <summary>How many people the room seats; at least <see cref="RoomEntityConstaints.CapacityMin"/>.</summary>
    public int Capacity { get; set; } = RoomEntityConstaints.DefaultCapacity;

    //Navigation properties
    public List<BookingEntity> Bookings { get; set; } = [];
    public List<RoomEquipmentEntity> Equipment { get; set; } = [];
}
