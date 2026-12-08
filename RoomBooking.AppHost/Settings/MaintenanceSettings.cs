namespace RoomBooking.AppHost.Settings;

public sealed class MaintenanceSettings
{
    /// <summary>How long the Web API waits for the maintenance service; the Web API's own default (10 s) when not set.</summary>
    public int? TimeoutSeconds { get; set; }
}
