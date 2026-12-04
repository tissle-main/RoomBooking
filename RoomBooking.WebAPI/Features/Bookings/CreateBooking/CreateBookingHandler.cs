using ErrorOr;
using Mediator;
using RoomBooking.Data;
using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.WebAPI.Features.Bookings.CreateBooking;

public sealed class CreateBookingHandler(AppDbContext thisDbContext, IBookingEmailFactory emailFactory, TimeProvider thisTimeProvider) : ICommandHandler<CreateBookingCommand, ErrorOr<BookingDto>>
{
    /// <summary>
    /// How long a request waits for a lock held by another request for the same room. Each of them holds the room only for a
    /// few milliseconds, so reaching this means the database is overloaded or a lock is stuck, and the client should retry later.
    /// </summary>
    public const int RoomLockTimeoutMilliseconds = 5000;
    private static readonly string SetLockTimeoutSql = string.Create(CultureInfo.InvariantCulture, $"SET LOCK_TIMEOUT {RoomLockTimeoutMilliseconds}");
    /// <summary>The SQL Server default: wait for a lock without a limit.</summary>
    private const string ResetLockTimeoutSql = "SET LOCK_TIMEOUT -1";
    /// <summary>SQL Server error 1222: "Lock request time out period exceeded".</summary>
    private const int SqlLockRequestTimeout = 1222;

    #region ICommandHandler<CreateBookingCommand, ErrorOr<BookingDto>>
    public async ValueTask<ErrorOr<BookingDto>> Handle(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        //The DbContext retries on transient errors, and a retrying context runs a transaction only inside its execution strategy:
        //a retry repeats the whole transaction, so each attempt starts from an empty change tracker.
        IExecutionStrategy strategy = thisDbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(
            async attemptCancellationToken =>
            {
                thisDbContext.ChangeTracker.Clear();
                return await CreateAsync(command, attemptCancellationToken);
            },
            cancellationToken
        );
    }
    #endregion

    /// <summary>
    /// Checks the period and saves the booking in one transaction that holds an update lock on the room's row until it ends.
    /// Requests for the same room, from any Web API instance, wait for each other here, so the next one sees the booking the
    /// previous one saved and gets the overlap conflict. Requests for other rooms are not blocked.
    /// A request waits for a lock at most <see cref="RoomLockTimeoutMilliseconds"/>, then gets <c>409 Booking.RoomBusy</c>
    /// instead of hanging until the command timeout and failing with 500.
    /// </summary>
    private async Task<ErrorOr<BookingDto>> CreateAsync(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await thisDbContext.Database.BeginTransactionAsync(cancellationToken);
        //LOCK_TIMEOUT belongs to the session, and a pooled connection is reused by other requests, so it is reset when done.
        //SET LOCK_TIMEOUT takes no parameter; the value is a constant of this class, not input.
        await thisDbContext.Database.ExecuteSqlRawAsync(SetLockTimeoutSql, cancellationToken);
        try
        {
            return await CreateInTransactionAsync(command, transaction, cancellationToken);
        }
        catch(Exception exception) when(IsLockTimeout(exception))
        {
            //The transaction is still open (a lock timeout cancels only the statement) and is rolled back when disposed.
            return BookingErrors.BookingRoomBusy(command.RoomId);
        }
        finally
        {
            if(thisDbContext.Database.GetDbConnection().State == ConnectionState.Open)
            {
                await thisDbContext.Database.ExecuteSqlRawAsync(ResetLockTimeoutSql, CancellationToken.None);
            }
        }
    }

    private static bool IsLockTimeout(Exception exception)
    {
        return exception is SqlException { Number: SqlLockRequestTimeout }
            || exception.InnerException is SqlException { Number: SqlLockRequestTimeout };
    }

    private async Task<ErrorOr<BookingDto>> CreateInTransactionAsync(
        CreateBookingCommand command,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        RoomEntity? room = await thisDbContext.Rooms
            .FromSql($"SELECT * FROM [Rooms] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {command.RoomId}")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if(room is null)
        {
            return RoomErrors.RoomNotFound(command.RoomId);
        }

        BookingEntity booking = command.ToSource();
        booking.UserId = command.User.Id;
        booking.PaymentState = room.IsFree ? BookingPaymentState.NotRequired : BookingPaymentState.PendingPayment;
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        if(booking.PaymentState == BookingPaymentState.PendingPayment)
        {
            booking.PendingPaymentExpireAt = now.AddMinutes(15);
        }
        booking.StartTime = booking.StartTime.ToUniversalTime();
        booking.EndTime = booking.EndTime.ToUniversalTime();

        bool isOverlapping = await thisDbContext.Bookings.AsNoTracking()
            .OccupyingPeriod(booking.RoomId, booking.StartTime, booking.EndTime, now)
            .AnyAsync(cancellationToken);
        if(isOverlapping)
        {
            return BookingErrors.BookingOverlaps();
        }

        await thisDbContext.Bookings.AddAsync(booking, cancellationToken);
        if(booking.PaymentState == BookingPaymentState.NotRequired)
        {
            string recipient = command.User.Email
                ?? throw new InvalidOperationException($"User {booking.UserId} does not have an email address.");
            await thisDbContext.EmailOutbox.AddAsync(emailFactory.Create(booking, room, recipient), cancellationToken);
        }
        await thisDbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return BookingDto.FromSource(booking);
    }
}