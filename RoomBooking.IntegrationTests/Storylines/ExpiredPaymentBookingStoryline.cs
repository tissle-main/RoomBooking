using System.Net;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Storylines;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class ExpiredPaymentBookingStoryline(AppFixture thisApp)
{
    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount,
        Guid PaidRoomId
    );

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        StorylineAccounts accounts = await CreateAccountsAndAddPaidRoomAsync(cancellationToken);

        //Act
        BookingDto firstBooking = await FirstAccountBooksPaidRoomAsync(accounts.PaidRoomId, cancellationToken);
        await ExpireFirstBookingAsync(firstBooking.Id, cancellationToken);
        await FirstAccountCannotPayExpiredBookingAsync(firstBooking.Id, cancellationToken);
        await SecondAccountBooksSamePeriodAsync(accounts, cancellationToken);
    }

    private async ValueTask<StorylineAccounts> CreateAccountsAndAddPaidRoomAsync(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        RoomEntity paidRoom = await thisApp.AddRoomAsync(isFree: false, cancellationToken);

        //Act
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        await Assert.That(users.Length).IsEqualTo(2);
        return new StorylineAccounts(users[0], users[1], paidRoom.Id);
    }

    private async ValueTask<BookingDto> FirstAccountBooksPaidRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        //Arrange
        CreateBookingCommand command = TestCommands.CreateBooking(roomId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);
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
            booking.PendingPaymentExpireAt = TestBookings.ExpiredPaymentAt;
            await db.SaveChangesAsync(cancellationToken);
        });

        //Assert
        DateTime? expiration = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Bookings.Where(item => item.Id == bookingId)
                .Select(item => (DateTime?)item.PendingPaymentExpireAt)
                .SingleAsync(cancellationToken);
        });
        await Assert.That(expiration).IsEqualTo(TestBookings.ExpiredPaymentAt);
    }

    private async ValueTask FirstAccountCannotPayExpiredBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand command = TestCommands.PayForBooking(bookingId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(item => item.Id == bookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
            await Assert.That(booking.PaymentTime).IsNull();
            int attempts = await db.PaymentAttempts.CountAsync(item => item.BookingId == bookingId, cancellationToken);
            await Assert.That(attempts).IsEqualTo(0);
        });
    }

    private async ValueTask SecondAccountBooksSamePeriodAsync(StorylineAccounts accounts, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.AuthenticateAsAsync(accounts.SecondAccount.User, accounts.SecondAccount.Password, cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(accounts.PaidRoomId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);
        BookingDto? booking = message.IsSuccessStatusCode
            ? await message.Content.ReadFromJsonAsync<BookingDto>(cancellationToken)
            : null;

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(booking).IsNotNull();
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            bool secondAccountHasBooking = await db.Bookings.AnyAsync(
                item => item.UserId == accounts.SecondAccount.User.Id
                        && item.RoomId == accounts.PaidRoomId
                        && item.StartTime == TestBookings.DefaultStart
                        && item.EndTime == TestBookings.DefaultEnd,
                cancellationToken
            );
            await Assert.That(secondAccountHasBooking).IsTrue();
        });
    }
}
