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
    private async ValueTask<(UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId)> CreateAuthenticatedRoomAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2)).ToArray();
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken);
        });
        return (users[0].User, users[1].User, roomId);
    }
    private async ValueTask<BookingEntity> SeedBookingAsync(
        Guid roomId,
        Guid userId,
        DateTimeOffset startTime,
        DateTimeOffset endTime,
        CancellationToken cancellationToken,
        BookingPaymentState paymentState = BookingPaymentState.NotRequired,
        DateTime? pendingPaymentExpiresAt = null,
        bool cancelled = false
    )
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
        {
            Faker<BookingEntity> faker = new Faker<BookingEntity>().Valid(roomId)
                .WithUserId(userId)
                .WithBookingPeriod(startTime, endTime)
                .WithPaymentState(paymentState);
            if(pendingPaymentExpiresAt is DateTime expiresAt)
            {
                faker.WithPendingPaymentExpiresAt(expiresAt);
            }
            if(cancelled)
            {
                faker.Cancelled();
            }
            List<BookingEntity> seeded = await faker.SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
            return seeded.Single();
        });
    }
    private async ValueTask<IBookingDto[]> GetBookingsForDayAsync(Guid roomId, DateOnly day, CancellationToken cancellationToken)
    {
        GetActiveBookingsQuery query = new(roomId, day);
        (HttpResponseMessage message, IBookingDto[]? bookings) = await thisApp.HttpClient.SendGetActiveBookings2(query, cancellationToken);
        using(message)
        {
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(bookings).IsNotNull();
            return bookings!;
        }
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        GetActiveBookingsQuery query = new(Guid.NewGuid(), DateOnly.FromDateTime(DateTime.Today));

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendGetActiveBookings(query, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldReturnFullBookingsForCurrentUserAndPeriodsForOthers(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId) context = await CreateAuthenticatedRoomAsync(cancellationToken);
        DateOnly day = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(2));
        DateTimeOffset start = new(day.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc));
        BookingEntity ownBooking = await SeedBookingAsync(context.RoomId, context.CurrentUser.Id, start, start.AddHours(1), cancellationToken);
        BookingEntity otherBooking = await SeedBookingAsync(context.RoomId, context.OtherUser.Id, start.AddHours(2), start.AddHours(3), cancellationToken);

        //Act
        IBookingDto[] bookings = await GetBookingsForDayAsync(context.RoomId, day, cancellationToken);

        //Assert
        await Assert.That(bookings.OfType<BookingDto>().ToArray()).IsEquivalentTo(
            [BookingDto.FromSource(ownBooking)],
            CollectionOrdering.Matching
        );
        await Assert.That(bookings.OfType<BookingPeriodDto>().ToArray()).IsEquivalentTo(
            [BookingPeriodDto.FromSource(otherBooking)],
            CollectionOrdering.Matching
        );
    }

    [Test]
    public async ValueTask Handler_ShouldReturnOnlyBookingsWithActivePaymentStates(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId) context = await CreateAuthenticatedRoomAsync(cancellationToken);
        DateOnly day = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(2));
        DateTimeOffset start = new(day.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc));
        DateTime now = DateTime.UtcNow;
        List<BookingEntity> activeBookings = [];
        activeBookings.Add(
            await SeedBookingAsync(
                context.RoomId,
                context.CurrentUser.Id,
                start,
                start.AddMinutes(30),
                cancellationToken,
                BookingPaymentState.NotRequired
            )
        );
        activeBookings.Add(
            await SeedBookingAsync(
                context.RoomId,
                context.CurrentUser.Id,
                start.AddHours(1),
                start.AddHours(1.5),
                cancellationToken,
                BookingPaymentState.PaymentSucceded
            )
        );
        activeBookings.Add(
            await SeedBookingAsync(
                context.RoomId,
                context.CurrentUser.Id,
                start.AddHours(2),
                start.AddHours(2.5),
                cancellationToken,
                BookingPaymentState.PendingPayment,
                now.AddMinutes(-1)
            )
        );
        await SeedBookingAsync(
            context.RoomId,
            context.CurrentUser.Id,
            start.AddHours(3),
            start.AddHours(3.5),
            cancellationToken,
            BookingPaymentState.PendingPayment,
            now.AddMinutes(10)
        );
        await SeedBookingAsync(
            context.RoomId,
            context.CurrentUser.Id,
            start.AddHours(4),
            start.AddHours(4.5),
            cancellationToken,
            BookingPaymentState.PaymentFailed
        );
        await SeedBookingAsync(
            context.RoomId,
            context.CurrentUser.Id,
            start.AddHours(5),
            start.AddHours(5.5),
            cancellationToken,
            BookingPaymentState.NotRequired,
            cancelled: true
        );

        //Act
        IBookingDto[] bookings = await GetBookingsForDayAsync(context.RoomId, day, cancellationToken);

        //Assert
        await Assert.That(bookings.OfType<BookingDto>().ToArray()).IsEquivalentTo(
            activeBookings.Select(BookingDto.FromSource).ToArray(),
            CollectionOrdering.Matching
        );
    }

    [Test]
    public async ValueTask Handler_ShouldIncludeBookingThatSpansTwoDaysInBothDays(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId) context = await CreateAuthenticatedRoomAsync(cancellationToken);
        DateOnly firstDay = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(2));
        DateTimeOffset start = new(firstDay.ToDateTime(new TimeOnly(23, 0), DateTimeKind.Utc));
        DateTimeOffset end = start.AddHours(2);
        BookingEntity booking = await SeedBookingAsync(context.RoomId, context.OtherUser.Id, start, end, cancellationToken);

        //Act
        IBookingDto[] firstDayBookings = await GetBookingsForDayAsync(context.RoomId, firstDay, cancellationToken);
        IBookingDto[] secondDayBookings = await GetBookingsForDayAsync(context.RoomId, firstDay.AddDays(1), cancellationToken);

        //Assert
        BookingPeriodDto expectedPeriod = BookingPeriodDto.FromSource(booking);
        await Assert.That(firstDayBookings.OfType<BookingPeriodDto>().ToArray()).IsEquivalentTo([expectedPeriod]);
        await Assert.That(secondDayBookings.OfType<BookingPeriodDto>().ToArray()).IsEquivalentTo([expectedPeriod]);
    }

    [Test]
    public async ValueTask Handler_ShouldNotIncludeBookingEndingAtMidnightInFollowingDay(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId) context = await CreateAuthenticatedRoomAsync(cancellationToken);
        DateOnly bookingDay = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(2));
        DateTimeOffset midnight = new(bookingDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        await SeedBookingAsync(context.RoomId, context.OtherUser.Id, midnight.AddHours(-1), midnight, cancellationToken);

        //Act
        IBookingDto[] followingDayBookings = await GetBookingsForDayAsync(context.RoomId, bookingDay.AddDays(1), cancellationToken);

        //Assert
        await Assert.That(followingDayBookings).IsEmpty();
    }

    [Test]
    public async ValueTask Handler_ShouldNotIncludeBookingStartingAtMidnightInPreviousDay(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity CurrentUser, UserEntity OtherUser, Guid RoomId) context = await CreateAuthenticatedRoomAsync(cancellationToken);
        DateOnly bookingDay = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(2));
        DateTimeOffset midnight = new(bookingDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        await SeedBookingAsync(context.RoomId, context.OtherUser.Id, midnight, midnight.AddHours(1), cancellationToken);

        //Act
        IBookingDto[] previousDayBookings = await GetBookingsForDayAsync(context.RoomId, bookingDay.AddDays(-1), cancellationToken);

        //Assert
        await Assert.That(previousDayBookings).IsEmpty();
    }
}