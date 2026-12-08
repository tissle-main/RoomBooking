using ErrorOr;
using Mediator;
using RoomBooking.Data;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.WebAPI.Features.Bookings.CreateBooking;

public sealed class CreateBookingHandler(AppDbContext thisDbContext, IBookingEmailFactory emailFactory, TimeProvider thisTimeProvider) : ICommandHandler<CreateBookingCommand, ErrorOr<BookingDto>>
{
    #region ICommandHandler<CreateBookingCommand, ErrorOr<BookingDto>>
    /// <summary>
    /// Checks the period and saves the booking under the room's lock (<see cref="RoomLock"/>), so the next request for the same
    /// room sees the booking this one saved and gets the overlap conflict.
    /// </summary>
    public async ValueTask<ErrorOr<BookingDto>> Handle(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        return await thisDbContext.ExecuteUnderRoomLockAsync(
            command.RoomId,
            (room, attemptCancellationToken) => CreateAsync(command, room, attemptCancellationToken),
            cancellationToken
        );
    }
    #endregion

    private async Task<ErrorOr<BookingDto>> CreateAsync(CreateBookingCommand command, RoomEntity room, CancellationToken cancellationToken)
    {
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

        bool isUnderMaintenance = await thisDbContext.MaintenanceWindows.AsNoTracking()
            .OverlapsMaintenance(booking.RoomId, booking.StartTime, booking.EndTime)
            .AnyAsync(cancellationToken);
        if(isUnderMaintenance)
        {
            return BookingErrors.BookingRoomUnderMaintenance(booking.RoomId);
        }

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
        return BookingDto.FromSource(booking);
    }
}
