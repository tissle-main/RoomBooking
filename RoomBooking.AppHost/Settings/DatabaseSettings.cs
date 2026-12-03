using RoomBooking.ServiceDefaults;

namespace RoomBooking.AppHost.Settings;

public sealed class DatabaseSettings
{
    /// <summary>
    /// The SQL Server database name. The SQL Server container is persistent and shared by local runs and tests,
    /// so tests use their own database: resetting it between tests must not delete local data.
    /// </summary>
    public string Name { get; set; } = AppHostResources.AppDatabase;
}
