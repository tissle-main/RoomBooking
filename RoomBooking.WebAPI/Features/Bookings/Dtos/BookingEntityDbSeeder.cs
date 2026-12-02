using Bogus;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

public static class BookingEntityDbSeeder
{
    extension(Faker<BookingEntity> thisFaker)
    {
        /// <summary>Generates exactly <paramref name="count"/> bookings and saves them.</summary>
        public async ValueTask<List<BookingEntity>> SeedDatabaseAsync(
            AppDbContext dbContext,
            CancellationToken cancellationToken,
            int count = 1
        )
        {
            List<BookingEntity> bookings = [];
            for(int index = 0; index < count; index++)
            {
                Faker<BookingEntity> faker = thisFaker.Clone();
                BookingEntity entity = faker.Generate();
                await dbContext.Bookings.AddAsync(entity, cancellationToken);
                bookings.Add(entity);
            }
            await dbContext.SaveChangesAsync(cancellationToken);
            return bookings;
        }
    }
}
