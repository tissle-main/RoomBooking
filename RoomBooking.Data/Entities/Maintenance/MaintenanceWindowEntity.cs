using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.Data.Entities.Maintenance;

/// <summary>
/// A period when a room is closed for repairs, imported from the facilities team's service. The whole list is replaced by every
/// successful import: a window is matched by <see cref="ExternalId"/>, and a window missing from the new list is deleted.
/// </summary>
public sealed class MaintenanceWindowEntity
{
    //Value properties
    public Guid Id { get; set; }
    /// <summary>The window's id in the facilities team's service; unique.</summary>
    public string ExternalId { get; set; } = "";
    public Guid RoomId { get; set; }
    /// <summary>The start of the window, in UTC.</summary>
    public DateTimeOffset StartTime { get; set; }
    /// <summary>The end of the window, in UTC; later than <see cref="StartTime"/>.</summary>
    public DateTimeOffset EndTime { get; set; }
    /// <summary>When the import that last created or confirmed this window ran (UTC).</summary>
    public DateTime ImportedAt { get; set; }

    //Navigation properties
    public RoomEntity? Room { get; set; }
}
