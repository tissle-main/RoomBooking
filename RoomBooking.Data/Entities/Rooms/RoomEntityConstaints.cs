namespace RoomBooking.Data.Entities.Rooms;

public static class RoomEntityConstaints
{
    public const int NameMaxLength = 100;
    public const int CapacityMin = 1;
    /// <summary>The capacity of a room nobody has set one for, including every room created before capacities existed.</summary>
    public const int DefaultCapacity = 4;
    public const int EquipmentCodeMaxLength = 32;
}
