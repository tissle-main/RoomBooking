using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using ErrorOr;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms;

namespace RoomBooking.WebAPI.Features.Bookings;

/// <summary>
/// The one rule for every operation that takes a room's period (creating a booking, paying again after a failed payment,
/// confirming a booking from a successful webhook, importing maintenance windows): the period is checked and taken in one transaction that first takes an update
/// lock on the room's row and holds it until the end. Such operations for the same room, from any Web API instance, run one after
/// another, so each sees what the previous one saved. Operations for other rooms are not blocked.
/// </summary>
public static class RoomLock
{
    /// <summary>
    /// How long an operation waits for a lock held by another operation for the same room. Each of them holds the room only for a
    /// few milliseconds, so reaching this means the database is overloaded or a lock is stuck, and the client should retry later.
    /// </summary>
    public const int TimeoutMilliseconds = 5000;
    private static readonly string SetLockTimeoutSql = string.Create(CultureInfo.InvariantCulture, $"SET LOCK_TIMEOUT {TimeoutMilliseconds}");
    /// <summary>The SQL Server default: wait for a lock without a limit.</summary>
    private const string ResetLockTimeoutSql = "SET LOCK_TIMEOUT -1";
    /// <summary>SQL Server error 1222: "Lock request time out period exceeded".</summary>
    private const int SqlLockRequestTimeout = 1222;

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that holds an update lock on room <paramref name="roomId"/>, and commits it
    /// only when <paramref name="work"/> returns a value; an error rolls back everything it saved.
    /// <para>
    /// The context retries on transient errors, and a retrying context runs a transaction only inside its execution strategy: a retry
    /// repeats the whole transaction, so the change tracker is cleared before each attempt and <paramref name="work"/> must read
    /// everything it changes itself, after the lock is taken. Entities it saved stay tracked after the call.
    /// </para>
    /// <para>
    /// Never call a remote service from <paramref name="work"/>: the room stays locked for every other request while it runs.
    /// </para>
    /// </summary>
    /// <returns>
    /// The result of <paramref name="work"/>; <c>404 Room.NotFound</c> when there is no such room; <c>409 Booking.RoomBusy</c>
    /// when the lock was not granted within <see cref="TimeoutMilliseconds"/> (instead of hanging until the command timeout and failing with 500).
    /// </returns>
    public static async Task<ErrorOr<T>> ExecuteUnderRoomLockAsync<T>(
        this AppDbContext db,
        Guid roomId,
        Func<RoomEntity, CancellationToken, Task<ErrorOr<T>>> work,
        CancellationToken cancellationToken
    )
    {
        return await db.ExecuteUnderRoomLocksAsync(
            [roomId],
            (rooms, attemptCancellationToken) => work(rooms[0], attemptCancellationToken),
            cancellationToken
        );
    }

    /// <summary>
    /// The same as <see cref="ExecuteUnderRoomLockAsync{T}"/> for an operation that changes several rooms at once (an import of
    /// maintenance windows): the transaction takes the update lock of every room in <paramref name="roomIds"/>, one by one in the
    /// order SQL Server sorts their ids, so two such operations take shared rooms in the same order and never deadlock. Operations on
    /// one room wait only for the rooms they share with it.
    /// <para>
    /// <paramref name="exclusiveLock"/>, when given, is taken before the rooms: an application lock held to the end of the transaction
    /// that serializes operations of one kind, whichever rooms they touch. Single-room operations never take it, so they cannot
    /// form a cycle with it. When it is not granted within <see cref="TimeoutMilliseconds"/>, its <c>BusyError</c> is returned.
    /// </para>
    /// </summary>
    /// <returns>
    /// The result of <paramref name="work"/>, which gets the locked rooms in locking order; <c>404 Room.NotFound</c> for the first
    /// room that does not exist; <c>409 Booking.RoomBusy</c> for the first room whose lock was not granted in time.
    /// </returns>
    public static async Task<ErrorOr<T>> ExecuteUnderRoomLocksAsync<T>(
        this AppDbContext db,
        IEnumerable<Guid> roomIds,
        Func<IReadOnlyList<RoomEntity>, CancellationToken, Task<ErrorOr<T>>> work,
        CancellationToken cancellationToken,
        ExclusiveLock? exclusiveLock = null
    )
    {
        //SQL Server compares uniqueidentifier values by their last bytes first; SqlGuid sorts the same way.
        Guid[] orderedRoomIds = roomIds.Distinct().OrderBy(id => new SqlGuid(id)).ToArray();
        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(
            async attemptCancellationToken =>
            {
                db.ChangeTracker.Clear();
                return await ExecuteInTransactionAsync(db, orderedRoomIds, exclusiveLock, work, attemptCancellationToken);
            },
            cancellationToken
        );
    }

    /// <summary>An application lock (<c>sp_getapplock</c>) taken before the rooms; see <see cref="ExecuteUnderRoomLocksAsync{T}"/>.</summary>
    public sealed record class ExclusiveLock(string Resource, Error BusyError);

    private static async Task<ErrorOr<T>> ExecuteInTransactionAsync<T>(
        AppDbContext db,
        IReadOnlyList<Guid> roomIds,
        ExclusiveLock? exclusiveLock,
        Func<IReadOnlyList<RoomEntity>, CancellationToken, Task<ErrorOr<T>>> work,
        CancellationToken cancellationToken
    )
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        //LOCK_TIMEOUT belongs to the session, and a pooled connection is reused by other requests, so it is reset when done.
        //SET LOCK_TIMEOUT takes no parameter; the value is a constant of this class, not input.
        await db.Database.ExecuteSqlRawAsync(SetLockTimeoutSql, cancellationToken);
        Guid? lockingRoomId = null;
        try
        {
            if(exclusiveLock is not null && !await TryTakeApplicationLockAsync(db, exclusiveLock.Resource, cancellationToken))
            {
                //The transaction is rolled back when disposed.
                return exclusiveLock.BusyError;
            }

            List<RoomEntity> rooms = new(roomIds.Count);
            foreach(Guid roomId in roomIds)
            {
                lockingRoomId = roomId;
                RoomEntity? room = await db.Rooms
                    .FromSql($"SELECT * FROM [Rooms] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {roomId}")
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if(room is null)
                {
                    return RoomErrors.RoomNotFound(roomId);
                }
                rooms.Add(room);
            }
            lockingRoomId = null;

            ErrorOr<T> result = await work(rooms, cancellationToken);
            if(!result.IsError)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            //Otherwise the transaction is rolled back when disposed.
            return result;
        }
        catch(Exception exception) when(IsLockTimeout(exception))
        {
            //The transaction is still open (a lock timeout cancels only the statement) and is rolled back when disposed.
            //A timeout inside work (a lock it took itself) is reported for the first room, like a single-room operation.
            return BookingErrors.BookingRoomBusy(lockingRoomId ?? roomIds.FirstOrDefault());
        }
        finally
        {
            if(db.Database.GetDbConnection().State == ConnectionState.Open)
            {
                await db.Database.ExecuteSqlRawAsync(ResetLockTimeoutSql, CancellationToken.None);
            }
        }
    }

    /// <summary>Takes an exclusive application lock owned by the current transaction; <c>false</c> when it was not granted in time.</summary>
    private static async Task<bool> TryTakeApplicationLockAsync(AppDbContext db, string resource, CancellationToken cancellationToken)
    {
        SqlParameter result = new("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout",
            [result, new SqlParameter("@resource", resource), new SqlParameter("@timeout", TimeoutMilliseconds)],
            cancellationToken
        );
        //0 and 1: granted (at once or after waiting); negative: timeout, cancelled, deadlock victim or a parameter error.
        return result.Value is int code && code >= 0;
    }

    private static bool IsLockTimeout(Exception exception)
    {
        return exception is SqlException { Number: SqlLockRequestTimeout }
            || exception.InnerException is SqlException { Number: SqlLockRequestTimeout };
    }
}
