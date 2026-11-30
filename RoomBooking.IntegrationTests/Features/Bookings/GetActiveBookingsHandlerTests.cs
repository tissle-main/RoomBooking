using Bogus;
using System.Net;
using TUnit.Assertions.Enums;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class GetActiveBookingsHandlerTests(AppFixture thisApp)
{
    private static Faker Faker { get; } = new();

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        GetActiveBookingsQuery query = new(Guid.NewGuid(), DateOnly.FromDateTime(DateTime.Today));

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendGetActiveBookings(query, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(System.Net.HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldReturnActiveBookingsForRoom(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2)).ToArray();
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            Guid[] roomIds = await db.Rooms.Select(r => r.Id).ToArrayAsync(cancellationToken);
            return Faker.PickRandom(roomIds);
        });
        DateTime now = DateTime.UtcNow;
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1))
                .WithPaymentState(BookingPaymentState.NotRequired)
                .WithPendingPaymentExpiresAt(now.AddMinutes(10))
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddHours(2))
                .WithPaymentState(BookingPaymentState.PaymentSucceded)
                .WithPendingPaymentExpiresAt(now.AddMinutes(10)).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(2), DateTimeOffset.UtcNow.AddHours(3))
                .WithPaymentState(BookingPaymentState.PendingPayment)
                .WithPendingPaymentExpiresAt(now.AddMinutes(-1))
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(3), DateTimeOffset.UtcNow.AddHours(4))
                .WithPaymentState(BookingPaymentState.PendingPayment)
                .WithPendingPaymentExpiresAt(now.AddMinutes(10)).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(4), DateTimeOffset.UtcNow.AddHours(5))
                .WithPaymentState(BookingPaymentState.PaymentFailed)
                .WithPendingPaymentExpiresAt(now.AddMinutes(-1)).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId)
                .WithUserId(users[0].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(5), DateTimeOffset.UtcNow.AddHours(6))
                .Cancelled()
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            await new Faker<BookingEntity>().Valid(roomId)
                .WithUserId(users[1].User.Id)
                .WithBookingPeriod(DateTimeOffset.UtcNow.AddHours(6), DateTimeOffset.UtcNow.AddHours(7))
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        GetActiveBookingsQuery query = new(roomId, DateOnly.FromDateTime(DateTime.Today));
        DateTime dayStart = query.Day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime dayEnd = query.Day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        //Act
        (HttpResponseMessage message, IBookingDto[]? bookings) = await thisApp.HttpClient.SendGetActiveBookings2(query, cancellationToken);
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(bookings).IsNotNull();

        //Assert
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            IQueryable<BookingEntity> activeBookings = db.Bookings.AsNoTracking().Where(
                b => b.RoomId == roomId
                    && !b.Cancelled
                    && (b.PaymentState == BookingPaymentState.NotRequired
                        || b.PaymentState == BookingPaymentState.PaymentSucceded
                        || (b.PaymentState == BookingPaymentState.PendingPayment && b.PendingPaymentExpireAt < now))
                    && b.StartTime < dayEnd
                    && b.EndTime > dayStart
            );
            BookingDto[] expectedUserBookings = await activeBookings.Where(b => b.UserId == users[0].User.Id)
                .Select(BookingDto.Projection).OrderBy(b => b.StartTime).ToArrayAsync(cancellationToken);
            BookingPeriodDto[] expectedOtherUserPeriods = await activeBookings.Where(b => b.UserId != users[0].User.Id)
                .Select(BookingPeriodDto.Projection).OrderBy(b => b.StartTime).ToArrayAsync(cancellationToken);
            await Assert.That(bookings!.OfType<BookingDto>().ToArray()).IsEquivalentTo(expectedUserBookings, CollectionOrdering.Matching);
            await Assert.That(bookings.OfType<BookingPeriodDto>().ToArray()).IsEquivalentTo(expectedOtherUserPeriods, CollectionOrdering.Matching);
        });
    }
}