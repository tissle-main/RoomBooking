using ErrorOr;
using Mediator;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Maintenance;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Maintenance.Services;

namespace RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;

public sealed class ImportMaintenanceHandler(
    AppDbContext thisDbContext,
    IMaintenanceClient thisMaintenanceClient,
    TimeProvider thisTimeProvider,
    ILogger<ImportMaintenanceHandler> thisLogger
) : ICommandHandler<ImportMaintenanceCommand, ErrorOr<ImportMaintenanceResponse>>
{
    /// <summary>The application lock that lets one import run at a time (see <see cref="RoomLock.ExecuteUnderRoomLocksAsync{T}"/>).</summary>
    public const string ImportLockResource = "RoomBooking.MaintenanceImport";

    #region ICommandHandler<ImportMaintenanceCommand, ErrorOr<ImportMaintenanceResponse>>
    /// <summary>
    /// Fetches and validates the whole list first, without any lock: a timeout or an invalid answer changes nothing. Then, in one
    /// transaction under the locks of the rooms in the list (<see cref="RoomLock"/>, the lock booking, paying and the payment webhook
    /// take), upserts the windows by external id and deletes the ones missing from the list. A booking for one of these rooms
    /// therefore sees either the old or the new schedule, never a mix. Rooms whose windows are only deleted are not locked:
    /// a deletion only makes a period available, so a booking refused by the old window is the most it can cause.
    /// </summary>
    public async ValueTask<ErrorOr<ImportMaintenanceResponse>> Handle(ImportMaintenanceCommand command, CancellationToken cancellationToken)
    {
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> fetched = await thisMaintenanceClient.GetWindowsAsync(cancellationToken);
        if(fetched.IsError)
        {
            return fetched.Errors;
        }
        IReadOnlyList<MaintenanceWindowData> windows = fetched.Value;

        Guid[] roomIds = windows.Select(w => w.RoomId).Distinct().ToArray();
        Guid[] knownRoomIds = await thisDbContext.Rooms.AsNoTracking()
            .Where(r => roomIds.Contains(r.Id))
            .Select(r => r.Id)
            .ToArrayAsync(cancellationToken);
        Guid[] unknownRoomIds = roomIds.Except(knownRoomIds).ToArray();
        if(unknownRoomIds.Length > 0)
        {
            thisLogger.LogWarning("Maintenance import rejected: unknown rooms {RoomIds}.", unknownRoomIds);
            return unknownRoomIds
                .Take(MaintenanceResponseParser.MaxReportedErrors)
                .Select(id => MaintenanceErrors.SourceResponseInvalid($"room '{id}' does not exist"))
                .ToList();
        }

        return await thisDbContext.ExecuteUnderRoomLocksAsync(
            roomIds,
            (_, attemptCancellationToken) => ApplyAsync(windows, attemptCancellationToken),
            cancellationToken,
            new RoomLock.ExclusiveLock(ImportLockResource, MaintenanceErrors.ImportInProgress())
        );
    }
    #endregion

    /// <summary>Runs under the locks and reads everything it changes after they are taken.</summary>
    private async Task<ErrorOr<ImportMaintenanceResponse>> ApplyAsync(IReadOnlyList<MaintenanceWindowData> windows, CancellationToken cancellationToken)
    {
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        List<MaintenanceWindowEntity> stored = await thisDbContext.MaintenanceWindows.ToListAsync(cancellationToken);
        //The same comparison as the database's unique index on ExternalId and the parser's duplicate check.
        Dictionary<string, MaintenanceWindowEntity> storedByExternalId = stored.ToDictionary(m => m.ExternalId, StringComparer.OrdinalIgnoreCase);

        int created = 0;
        int updated = 0;
        HashSet<MaintenanceWindowEntity> kept = [];
        foreach(MaintenanceWindowData window in windows)
        {
            if(storedByExternalId.TryGetValue(window.ExternalId, out MaintenanceWindowEntity? entity))
            {
                if(entity.RoomId != window.RoomId || entity.StartTime != window.Start || entity.EndTime != window.End)
                {
                    updated++;
                }
                entity.ExternalId = window.ExternalId;
                entity.RoomId = window.RoomId;
                entity.StartTime = window.Start;
                entity.EndTime = window.End;
                entity.ImportedAt = now;
                kept.Add(entity);
            }
            else
            {
                created++;
                await thisDbContext.MaintenanceWindows.AddAsync(new MaintenanceWindowEntity
                {
                    ExternalId = window.ExternalId,
                    RoomId = window.RoomId,
                    StartTime = window.Start,
                    EndTime = window.End,
                    ImportedAt = now
                }, cancellationToken);
            }
        }
        MaintenanceWindowEntity[] removed = stored.Where(m => !kept.Contains(m)).ToArray();
        thisDbContext.MaintenanceWindows.RemoveRange(removed);
        await thisDbContext.SaveChangesAsync(cancellationToken);

        Guid[] conflictingBookingIds = await FindConflictingBookingsAsync(windows, cancellationToken);
        if(conflictingBookingIds.Length > 0)
        {
            thisLogger.LogWarning(
                "Imported maintenance windows overlap confirmed bookings {BookingIds}; the bookings are kept.", conflictingBookingIds
            );
        }
        thisLogger.LogInformation(
            "Imported {Imported} maintenance windows: {Created} created, {Updated} updated, {Deleted} deleted.",
            windows.Count, created, updated, removed.Length
        );
        return new ImportMaintenanceResponse(windows.Count, created, updated, removed.Length, conflictingBookingIds);
    }

    /// <summary>
    /// Confirmed bookings (free or paid, not cancelled) that overlap any of <paramref name="windows"/>. One query per room reads the
    /// bookings within the span of its windows; the exact overlap is checked here.
    /// </summary>
    private async Task<Guid[]> FindConflictingBookingsAsync(IReadOnlyList<MaintenanceWindowData> windows, CancellationToken cancellationToken)
    {
        HashSet<Guid> conflicts = [];
        foreach(IGrouping<Guid, MaintenanceWindowData> room in windows.GroupBy(w => w.RoomId))
        {
            DateTimeOffset spanStart = room.Min(w => w.Start);
            DateTimeOffset spanEnd = room.Max(w => w.End);
            var bookings = await thisDbContext.Bookings.AsNoTracking()
                .Where(b => b.RoomId == room.Key
                            && !b.Cancelled
                            && (b.PaymentState == BookingPaymentState.NotRequired || b.PaymentState == BookingPaymentState.PaymentSucceded)
                            && b.StartTime < spanEnd
                            && b.EndTime > spanStart)
                .Select(b => new { b.Id, b.StartTime, b.EndTime })
                .ToArrayAsync(cancellationToken);
            foreach(var booking in bookings)
            {
                if(room.Any(w => booking.StartTime < w.End && booking.EndTime > w.Start))
                {
                    conflicts.Add(booking.Id);
                }
            }
        }
        return conflicts.Order().ToArray();
    }
}
