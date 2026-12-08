namespace RoomBooking.WebAPI.Features.Maintenance.Services;

/// <summary>One validated window from the maintenance service; <see cref="Start"/> and <see cref="End"/> are UTC, <c>End &gt; Start</c>.</summary>
public sealed record class MaintenanceWindowData(string ExternalId, Guid RoomId, DateTimeOffset Start, DateTimeOffset End);
