namespace RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;

/// <summary>
/// The result of a successful import.
/// </summary>
/// <param name="Imported">Windows in the imported list; the stored schedule now holds exactly these.</param>
/// <param name="Created">Windows with an external id that was not stored before.</param>
/// <param name="Updated">Stored windows whose room or period changed.</param>
/// <param name="Deleted">Stored windows missing from the list, whose periods are available again.</param>
/// <param name="ConflictingBookingIds">
/// Confirmed bookings (free or paid, not cancelled) that overlap an imported window. They are kept; the facilities team or the
/// organisers resolve them. Bookings still waiting for payment are not listed: their payment is refused instead.
/// </param>
public sealed record class ImportMaintenanceResponse(
    int Imported,
    int Created,
    int Updated,
    int Deleted,
    IReadOnlyList<Guid> ConflictingBookingIds
);
