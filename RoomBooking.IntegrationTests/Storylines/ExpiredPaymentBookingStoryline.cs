using System.Net;
using Bogus;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Storylines;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class ExpiredPaymentBookingStoryline(AppFixture thisApp)
{
    private static DateTimeOffset BookingStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);
    private static DateTime ExpiredPaymentAt { get; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount,
        Guid PaidRoomId,
        bool OriginalRoomState
    );

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        StorylineAccounts accounts = await CreateAccountsAndGetPaidRoomAsync(cancellationToken);

        //Act
        try
        {
            BookingDto firstBooking = await FirstAccountBooksPaidRoomAsync(accounts.PaidRoomId, cancellationToken);
            await ExpireFirstBookingAsync(firstBooking.Id, cancellationToken);
            await FirstAccountCannotPayExpiredBookingAsync(firstBooking.Id, cancellationToken);
            await SecondAccountBooksSamePeriodAsync(accounts, cancellationToken);
        }
        finally
        {
            await RestoreRoomStateAsync(accounts, cancellationToken);
        }
    }

    private async ValueTask<StorylineAccounts> CreateAccountsAndGetPaidRoomAsync(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2))
            .OrderBy(account => account.User.Email)
            .ToArray();
        (Guid Id, bool OriginalRoomState) paidRoom = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.OrderBy(item => item.Name).FirstAsync(cancellationToken);
            bool originalRoomState = room.IsFree;
            room.IsFree = false;
            await db.SaveChangesAsync(cancellationToken);
            return (room.Id, originalRoomState);
        });

        //Act
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        await Assert.That(users.Length).IsEqualTo(2);
        await Assert.That(paidRoom.Id).IsNotEqualTo(Guid.Empty);
        return new StorylineAccounts(users[0], users[1], paidRoom.Id, paidRoom.OriginalRoomState);
    }

    private async ValueTask<BookingDto> FirstAccountBooksPaidRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        //Arrange
        CreateBookingCommand command = CreateBooking(roomId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);
        BookingDto? booking = message.IsSuccessStatusCode
            ? await message.Content.ReadFromJsonAsync<BookingDto>(cancellationToken)
            : null;

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(booking).IsNotNull();
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? entity = await db.Bookings.SingleOrDefaultAsync(item => item.Id == booking!.Id, cancellationToken);
            await Assert.That(entity).IsNotNull();
            await Assert.That(entity!.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
        });
        return booking!;
    }

    private async ValueTask ExpireFirstBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Act
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(item => item.Id == bookingId, cancellationToken);
            booking.PendingPaymentExpireAt = ExpiredPaymentAt;
            await db.SaveChangesAsync(cancellationToken);
        });

        //Assert
        DateTime? expiration = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Bookings.Where(item => item.Id == bookingId)
                .Select(item => (DateTime?)item.PendingPaymentExpireAt)
                .SingleAsync(cancellationToken);
        });
        await Assert.That(expiration).IsEqualTo(ExpiredPaymentAt);
    }

    private async ValueTask FirstAccountCannotPayExpiredBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookingId).Generate();
        DateTime beforePaymentAttempt = DateTime.UtcNow;

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);
        DateTime afterPaymentAttempt = DateTime.UtcNow;

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(item => item.Id == bookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.PaymentTime).IsNotNull();
            await Assert.That(booking.PaymentTime!.Value >= beforePaymentAttempt && booking.PaymentTime.Value <= afterPaymentAttempt).IsTrue();
        });
    }

    private async ValueTask SecondAccountBooksSamePeriodAsync(StorylineAccounts accounts, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.AuthenticateAsAsync(accounts.SecondAccount.User, accounts.SecondAccount.Password, cancellationToken);
        CreateBookingCommand command = CreateBooking(accounts.PaidRoomId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);
        BookingDto? booking = message.IsSuccessStatusCode
            ? await message.Content.ReadFromJsonAsync<BookingDto>(cancellationToken)
            : null;

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(booking).IsNotNull();
        await Assert.That(booking!.StartTime).IsEqualTo(BookingStart);
        await Assert.That(booking.EndTime).IsEqualTo(BookingEnd);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? entity = await db.Bookings.SingleOrDefaultAsync(item => item.Id == booking.Id, cancellationToken);
            await Assert.That(entity).IsNotNull();
            await Assert.That(entity!.UserId).IsEqualTo(accounts.SecondAccount.User.Id);
            await Assert.That(entity.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
        });
    }

    private async ValueTask RestoreRoomStateAsync(StorylineAccounts accounts, CancellationToken cancellationToken)
    {
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.SingleAsync(item => item.Id == accounts.PaidRoomId, cancellationToken);
            room.IsFree = accounts.OriginalRoomState;
            await db.SaveChangesAsync(cancellationToken);
        });
    }

    private static CreateBookingCommand CreateBooking(Guid roomId)
    {
        return new CreateBookingCommand(new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd));
    }
}
