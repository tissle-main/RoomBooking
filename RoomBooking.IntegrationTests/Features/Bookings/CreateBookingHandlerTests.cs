using Bogus;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class CreateBookingHandlerTests(AppFixture thisApp)
{
    private static DateTimeOffset BookingStartTime { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEndTime { get; } = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static DateTime ExpiredPaymentAt { get; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime ActivePaymentExpiresAt { get; } = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private async ValueTask<Guid> GetRoomIdAsync(CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Rooms.OrderBy(room => room.Name).Select(room => room.Id).FirstAsync(cancellationToken);
        });
    }
    private static Faker<BookingEntity> CreateBookingFaker(Guid roomId)
    {
        return new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStartTime, BookingEndTime);
    }

    [Test]
    [Arguments(true, BookingPaymentState.NotRequired)]
    [Arguments(false, BookingPaymentState.PendingPayment)]
    public async ValueTask Handler_ShouldCreateBooking(bool roomIsFree, BookingPaymentState expectedPaymentState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.OrderBy(room => room.Name).FirstAsync(cancellationToken);
            room.IsFree = roomIsFree;
            await db.SaveChangesAsync(cancellationToken);
            return room.Id;
        });
        CreateBookingCommand command = new(CreateBookingFaker(roomId));
        DateTime beforeCreate = DateTime.UtcNow;

        //Act
        (HttpResponseMessage message, BookingDto? booking) = await thisApp.HttpClient.SendCreateBooking2(command, cancellationToken);
        await Assert.That(message.IsSuccessStatusCode).IsTrue();
        await Assert.That(booking).IsNotNull();

        //Assert
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? bookingEntity = await db.Bookings.SingleOrDefaultAsync(cancellationToken);
            await Assert.That(bookingEntity).IsNotNull();
            await Assert.That(BookingDto.FromSource(bookingEntity)).IsEquivalentTo(booking);
            await Assert.That(bookingEntity.Title).IsEqualTo(command.Title);
            await Assert.That(bookingEntity.StartTime).IsEqualTo(command.StartTime.ToUniversalTime());
            await Assert.That(bookingEntity.EndTime).IsEqualTo(command.EndTime.ToUniversalTime());
            await Assert.That(bookingEntity.UserId).IsEqualTo(user.Id);
            await Assert.That(bookingEntity.PaymentState).IsEqualTo(expectedPaymentState);
            await Assert.That(bookingEntity.PaymentTime).IsNull();
            if(expectedPaymentState == BookingPaymentState.PendingPayment)
            {
                DateTime earliestExpiry = beforeCreate.AddMinutes(15);
                DateTime latestExpiry = DateTime.UtcNow.AddMinutes(15);
                await Assert.That(bookingEntity.PendingPaymentExpireAt >= earliestExpiry
                                  && bookingEntity.PendingPaymentExpireAt <= latestExpiry).IsTrue();
            }
        });
    }

    [Test]
    [Arguments(0)]
    [Arguments(30)]
    [Arguments(-30)]
    public async ValueTask Handler_ShouldFail_WhenOverlaps(int minutesOffset, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await GetRoomIdAsync(cancellationToken);
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await CreateBookingFaker(roomId).WithUserId(user.Id).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        BookingEntity booking = bookings.Single();
        var command = new CreateBookingCommand(CreateBookingFaker(booking.RoomId)) with
        {
            StartTime = booking.StartTime.AddMinutes(minutesOffset),
            EndTime = booking.EndTime.AddMinutes(minutesOffset)
        };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    [Arguments(BookingPaymentState.NotRequired, false, true)]
    [Arguments(BookingPaymentState.PaymentSucceded, false, true)]
    [Arguments(BookingPaymentState.PendingPayment, false, true)]
    [Arguments(BookingPaymentState.PendingPayment, true, false)]
    [Arguments(BookingPaymentState.PaymentFailed, true, false)]
    public async ValueTask Handler_ShouldConsiderPaymentState_WhenCheckingOverlaps(
        BookingPaymentState existingPaymentState,
        bool existingPaymentIsExpired,
        bool shouldOverlap,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await GetRoomIdAsync(cancellationToken);
        BookingEntity existingBooking = CreateBookingFaker(roomId).WithUserId(user.Id)
            .WithPaymentState(existingPaymentState)
            .WithPendingPaymentExpiresAt(existingPaymentIsExpired ? ExpiredPaymentAt : ActivePaymentExpiresAt)
            .Generate();
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.Bookings.AddAsync(existingBooking, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        var command = new CreateBookingCommand(CreateBookingFaker(roomId)) with
        {
            StartTime = existingBooking.StartTime,
            EndTime = existingBooking.EndTime
        };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        if(shouldOverlap)
        {
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        }
        else
        {
            await Assert.That(message.IsSuccessStatusCode).IsTrue();
        }
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        CreateBookingCommand command = new(CreateBookingFaker(Guid.NewGuid()));

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenTitleIsEmpty(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await GetRoomIdAsync(cancellationToken);
        CreateBookingCommand command = new(CreateBookingFaker(roomId).WithEmptyTitle());

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenTitleIsTooLarge(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await GetRoomIdAsync(cancellationToken);
        CreateBookingCommand command = new(CreateBookingFaker(roomId).WithTooLargeTitle());

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingPeriodIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await GetRoomIdAsync(cancellationToken);
        CreateBookingCommand command = new(CreateBookingFaker(roomId).WithBookingPeriod(BookingEndTime, BookingStartTime));

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }
}