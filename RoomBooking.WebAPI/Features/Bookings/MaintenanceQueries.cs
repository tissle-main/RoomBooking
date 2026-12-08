using RoomBooking.Data.Entities.Maintenance;

namespace RoomBooking.WebAPI.Features.Bookings;

public static class MaintenanceQueries
{
    /// <summary>
    /// Maintenance windows of the room that overlap the period. Windows end where they say: a period that starts exactly at a
    /// window's end (or ends at its start) does not overlap it.
    /// </summary>
    public static IQueryable<MaintenanceWindowEntity> OverlapsMaintenance(
        this IQueryable<MaintenanceWindowEntity> windows,
        Guid roomId,
        DateTimeOffset start,
        DateTimeOffset end
    )
    {
        return windows.Where(m => m.RoomId == roomId && start < m.EndTime && end > m.StartTime);
    }
}
