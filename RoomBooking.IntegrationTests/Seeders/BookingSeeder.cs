using RoomBooking.Testing;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>Writes bookings straight to the database, for states the API cannot reach quickly (expired, failed, cancelled).</summary>
public static class BookingSeeder
{
    public static async ValueTask<BookingEntity> AddBookingAsync(this AppFixture app, BookingEntity booking, CancellationToken cancellationToken)
    {
        await app.ExecuteDbContextAsync(async db =>
        {
            await db.Bookings.AddAsync(booking, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return booking;
    }

    /// <summary>
    /// Registers and logs in a user, and gives them a booking of a paid room that waits for payment.
    /// The payment hold is active unless <paramref name="pendingPaymentExpiresAt"/> says otherwise.
    /// </summary>
    public static async ValueTask<(UserEntity User, BookingEntity Booking)> AddUserWithPendingBookingAsync(
        this AppFixture app,
        CancellationToken cancellationToken,
        BookingPaymentState paymentState = BookingPaymentState.PendingPayment,
        DateTime? pendingPaymentExpiresAt = null
    )
    {
        (UserEntity user, _) = await app.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await app.AddRoomAsync(isFree: false, cancellationToken);
        BookingEntity booking = await app.AddBookingAsync(
            TestBookings.Create(
                room.Id,
                user.Id,
                paymentState: paymentState,
                pendingPaymentExpiresAt: pendingPaymentExpiresAt ?? TestBookings.ActivePaymentExpiresAt
            ),
            cancellationToken
        );
        return (user, booking);
    }
}
