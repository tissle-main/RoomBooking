using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Maintenance.Options;

/// <summary>The facilities team's service that publishes maintenance windows (a WireMock.Net service in local runs).</summary>
public sealed class MaintenanceOptions
{
    public const string SectionName = "Maintenance";

    /// <summary>The service address; the AppHost sets it to the WireMock.Net resource.</summary>
    [Required]
    public string BaseUrl { get; set; } = "https+http://roombooking-maintenance";

    /// <summary>
    /// How long one import waits for the whole answer of the service, body included. There are no retries: a timeout fails the
    /// import at once and keeps the last imported schedule; the administrator repeats the import.
    /// </summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 10;
}
