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
}
