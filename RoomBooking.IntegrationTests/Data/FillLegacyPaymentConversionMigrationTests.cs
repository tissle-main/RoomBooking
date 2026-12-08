using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace RoomBooking.IntegrationTests.Data;

/// <summary>
/// Migration FillLegacyPaymentConversion on data: in a database of its own, migrated to the migration before it, attempts are stored
/// as AddPaymentCurrencyConversion left them (rate 0, amount in EUR 0.00, date 0001-01-01, empty source), next to an attempt created
/// with a rate. Then the database is migrated to the latest migration.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class FillLegacyPaymentConversionMigrationTests(AppFixture thisApp)
{
    private const string MigrationBefore = "20261204085529_AddAccountantRole";

    private static PaymentAttemptEntity Legacy(Guid bookingId, string providerPaymentId, decimal amount, string currency, DateTime createdAt)
    {
        return new PaymentAttemptEntity
        {
            BookingId = bookingId, ProviderPaymentId = providerPaymentId, Amount = amount, Currency = currency,
            AmountTarget = 0m, ExchangeRate = 0m, ExchangeRateDate = new DateOnly(1, 1, 1), ExchangeRateSource = "",
            Status = PaymentAttemptStatus.Succeeded, CreatedAt = createdAt, CompletedAt = createdAt
        };
    }

    [Test]
    public async ValueTask Migration_ShouldFillLegacyEurAndLeaveOtherCurrenciesUnknown(CancellationToken cancellationToken)
    {
        //Arrange
        DbContextOptions<AppDbContext> options = thisApp.CreateDbOptions($"migration_{Guid.NewGuid():N}");
        await using AppDbContext db = new(options);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync(MigrationBefore, cancellationToken);
            UserEntity user = new() { UserName = TestUsers.UniqueEmail(), Email = "user@example.test" };
            //The room is written with the columns it had at MigrationBefore: the current model has columns added later (Capacity).
            RoomEntity room = new() { Name = "Room" };
            await db.Database.ExecuteSqlAsync($"INSERT INTO Rooms (Id, Name, IsFree) VALUES ({room.Id}, {room.Name}, {room.IsFree})", cancellationToken);
            await db.AddAsync(user, cancellationToken);
            BookingEntity booking = TestBookings.Create(room.Id, user.Id, paymentState: BookingPaymentState.PaymentSucceded);
            await db.Bookings.AddAsync(booking, cancellationToken);
            DateTime createdAt = new(2026, 11, 30, 23, 30, 0, DateTimeKind.Utc);
            PaymentAttemptEntity legacyEur = Legacy(booking.Id, "pay_eur", 20m, "EUR", createdAt);
            PaymentAttemptEntity legacyUsd = Legacy(booking.Id, "pay_usd", 100m, "USD", createdAt);
            PaymentAttemptEntity converted = Legacy(booking.Id, "pay_new", 100m, "USD", createdAt);
            converted.AmountTarget = 80m;
            converted.ExchangeRate = 0.8m;
            converted.ExchangeRateDate = new DateOnly(2026, 11, 30);
            converted.ExchangeRateSource = "Fixed";
            await db.PaymentAttempts.AddRangeAsync([legacyEur, legacyUsd, converted], cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();

            //Act
            await db.GetService<IMigrator>().MigrateAsync(cancellationToken: cancellationToken);

            //Assert
            Dictionary<string, PaymentAttemptEntity> attempts = await db.PaymentAttempts.AsNoTracking()
                .ToDictionaryAsync(a => a.ProviderPaymentId!, cancellationToken);
            PaymentAttemptEntity eur = attempts["pay_eur"];
            await Assert.That(eur.ExchangeRate).IsEqualTo(1m);
            await Assert.That(eur.AmountTarget).IsEqualTo(20m);
            await Assert.That(eur.ExchangeRateDate).IsEqualTo(new DateOnly(2026, 11, 30));
            await Assert.That(eur.ExchangeRateSource).IsEqualTo("Identity");
            PaymentAttemptEntity usd = attempts["pay_usd"];
            await Assert.That(usd.ExchangeRate).IsNull();
            await Assert.That(usd.AmountTarget).IsNull();
            await Assert.That(usd.ExchangeRateDate).IsNull();
            await Assert.That(usd.ExchangeRateSource).IsNull();
            PaymentAttemptEntity unchanged = attempts["pay_new"];
            await Assert.That(unchanged.ExchangeRate).IsEqualTo(0.8m);
            await Assert.That(unchanged.AmountTarget).IsEqualTo(80m);
            await Assert.That(unchanged.ExchangeRateSource).IsEqualTo("Fixed");

            //The check constraint keeps the conversion whole: a half-filled one cannot be stored.
            PaymentAttemptEntity halfFilled = Legacy(booking.Id, "pay_half", 1m, "USD", createdAt);
            halfFilled.ExchangeRateSource = null;
            await db.PaymentAttempts.AddAsync(halfFilled, cancellationToken);
            await Assert.That(async () => await db.SaveChangesAsync(cancellationToken)).Throws<DbUpdateException>();
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
