using ErrorOr;
using Mediator;
using RoomBooking.Data;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Features.Bookings.Dtos;

namespace RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

public sealed class GetActiveBookingsHandler(
    AppDbContext thisDbContext,
    TimeProvider thisTimeProvider
) : IQueryHandler<GetActiveBookingsQuery, ErrorOr<IEnumerable<IBookingDto>>>
{
    #region IQueryHandler<GetActiveBookingsQuery, ErrorOr<IEnumerable<IBookingDto>>>
    public async ValueTask<ErrorOr<IEnumerable<IBookingDto>>> Handle(GetActiveBookingsQuery query, CancellationToken cancellationToken)
    {
        RoomEntity? room = await thisDbContext.Rooms.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == query.RoomId,
            cancellationToken
        );
        if(room is null)
        {
            return RoomErrors.RoomNotFound(query.RoomId);
        }

        DateTime dayStart = query.Day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime dayEnd = query.Day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        IQueryable<BookingEntity> activeBookings = thisDbContext.Bookings.AsNoTracking().Where(
            b => b.RoomId == room.Id
                 && !b.Cancelled
                 && (b.PaymentState == BookingPaymentState.NotRequired
                     || b.PaymentState == BookingPaymentState.PaymentSucceded
                     || (b.PaymentState == BookingPaymentState.PendingPayment && b.PendingPaymentExpireAt > now))
                 && b.StartTime < dayEnd
                 && b.EndTime > dayStart
        );
        Guid currentUserId = query.User.Id;

        BookingDto[] userBookings = await activeBookings.Where(b => b.UserId == currentUserId)
            .OrderBy(b => b.StartTime)
            .Select(BookingDto.Projection)
            .ToArrayAsync(cancellationToken);
        BookingPeriodDto[] otherUserBookingPeriods = await activeBookings.Where(b => b.UserId != currentUserId)
            .OrderBy(b => b.StartTime)
            .Select(BookingPeriodDto.Projection)
            .ToArrayAsync(cancellationToken);
        MaintenancePeriodDto[] maintenancePeriods = (await thisDbContext.MaintenanceWindows.AsNoTracking()
                .OverlapsMaintenance(room.Id, dayStart, dayEnd)
                .OrderBy(m => m.StartTime)
                .ToArrayAsync(cancellationToken))
            .Select(MaintenancePeriodDto.FromSource)
            .ToArray();

        return userBookings.Cast<IBookingDto>()
            .Concat(otherUserBookingPeriods)
            .Concat(maintenancePeriods)
            .OrderBy(b => b.StartTime)
            .ToArray();
    }
    #endregion
}