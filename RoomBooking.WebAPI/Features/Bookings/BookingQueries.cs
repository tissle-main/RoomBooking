using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings;

public static class BookingQueries
{
    /// <summary>
    /// Bookings of the room that hold the period at <paramref name="now"/>: not cancelled and either free, paid,
    /// or waiting for payment with an active hold. A failed or expired payment releases the period.
    /// </summary>
    public static IQueryable<BookingEntity> OccupyingPeriod(
        this IQueryable<BookingEntity> bookings,
        Guid roomId,
        DateTimeOffset start,
        DateTimeOffset end,
        DateTime now
    )
    {
        return bookings.Where(b => b.RoomId == roomId
                                   && !b.Cancelled
                                   && (b.PaymentState == BookingPaymentState.NotRequired
                                       || b.PaymentState == BookingPaymentState.PaymentSucceded
                                       || (b.PaymentState == BookingPaymentState.PendingPayment && b.PendingPaymentExpireAt > now))
                                   && start < b.EndTime
                                   && end > b.StartTime);
    }

    /// <summary>Bookings other than <paramref name="booking"/> that hold its period at <paramref name="now"/>.</summary>
    public static IQueryable<BookingEntity> OccupyingPeriodOf(this IQueryable<BookingEntity> bookings, BookingEntity booking, DateTime now)
    {
        return bookings.OccupyingPeriod(booking.RoomId, booking.StartTime, booking.EndTime, now).Where(b => b.Id != booking.Id);
    }
}
