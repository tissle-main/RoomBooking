using RoomBooking.Data.Entities.Maintenance;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

/// <summary>A period of the schedule when the room is closed for repairs; it cannot be booked.</summary>
public sealed class MaintenancePeriodDto : IBookingDto
{
    /// <summary>The reason shown in the schedule for every maintenance window.</summary>
    public const string MaintenanceReason = "Технічні роботи";

    public DateTimeOffset StartTime { get; init; }
    public DateTimeOffset EndTime { get; init; }
    public string Reason { get; init; } = MaintenanceReason;

    public static MaintenancePeriodDto FromSource(MaintenanceWindowEntity window)
    {
        return new MaintenancePeriodDto { StartTime = window.StartTime, EndTime = window.EndTime };
    }
}
