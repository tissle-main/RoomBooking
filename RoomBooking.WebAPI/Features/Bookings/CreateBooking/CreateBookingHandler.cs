using ErrorOr;
using Mediator;
using RoomBooking.Data;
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
    /// </summary>
    private async Task<ErrorOr<BookingDto>> CreateAsync(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await thisDbContext.Database.BeginTransactionAsync(cancellationToken);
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