using System.Net;
using Bogus;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.BookingStoryline;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class DownloadBookingStoryline(AppFixture thisApp)
{
    private static DateTimeOffset BookingStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);

    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount
    );

    private sealed record StorylineRooms(
        RoomEntity FreeRoom,
        bool OriginalFreeRoomState,
        RoomEntity PaidRoom,
        bool OriginalPaidRoomState
    );

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        StorylineRooms rooms = await GetRoomsAsync(cancellationToken);
        try
        {
            StorylineAccounts accounts = await CreateAccountsAsync(cancellationToken);
            BookingDto freeBooking = await FirstAccountBooksFreeRoomAsync(rooms.FreeRoom.Id, cancellationToken);
            string firstCalendar = await FirstAccountDownloadsBookingAsync(freeBooking.Id, cancellationToken);
            await FirstAccountDownloadsSameBookingAgainAsync(freeBooking.Id, firstCalendar, cancellationToken);
            await FirstAccountCannotDownloadCancelledBookingAsync(freeBooking.Id, cancellationToken);

            BookingDto paidBooking = await FirstAccountBooksPaidRoomAsync(rooms.PaidRoom.Id, cancellationToken);
            await FirstAccountCannotDownloadUnpaidBookingAsync(paidBooking.Id, cancellationToken);
            await FirstAccountPaysAndDownloadsBookingAsync(paidBooking.Id, cancellationToken);
            await SecondAccountCannotDownloadFirstAccountsBookingAsync(accounts, paidBooking.Id, cancellationToken);
        }
        finally
        {
            await RestoreRoomStatesAsync(rooms, cancellationToken);
        }
    }

    private async ValueTask<StorylineRooms> GetRoomsAsync(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        StorylineRooms rooms = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity[] availableRooms = await db.Rooms.OrderBy(room => room.Name).Take(2).ToArrayAsync(cancellationToken);
            await Assert.That(availableRooms.Length).IsEqualTo(2);
            bool originalFreeRoomState = availableRooms[0].IsFree;
            bool originalPaidRoomState = availableRooms[1].IsFree;
            availableRooms[0].IsFree = true;
            availableRooms[1].IsFree = false;
            await db.SaveChangesAsync(cancellationToken);
            return new StorylineRooms(availableRooms[0], originalFreeRoomState, availableRooms[1], originalPaidRoomState);
        });

        //Assert
        await Assert.That(rooms.FreeRoom.IsFree).IsTrue();
        await Assert.That(rooms.PaidRoom.IsFree).IsFalse();
        return rooms;
    }

    private async ValueTask<StorylineAccounts> CreateAccountsAsync(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2))
            .OrderBy(account => account.User.Email)
            .ToArray();

        //Act
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        await Assert.That(users.Length).IsEqualTo(2);
        return new StorylineAccounts(users[0], users[1]);
    }

    private async ValueTask<BookingDto> FirstAccountBooksFreeRoomAsync(
        Guid roomId,
        CancellationToken cancellationToken
    )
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
            await Assert.That(entity!.PaymentState).IsEqualTo(BookingPaymentState.NotRequired);
        });
        return booking!;
    }

    private async ValueTask<string> FirstAccountDownloadsBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);
        string calendar = await message.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(calendar.Contains($"UID:{bookingId:D}")).IsTrue();
        return calendar;
    }

    private async ValueTask FirstAccountDownloadsSameBookingAgainAsync(
        Guid bookingId,
        string firstCalendar,
        CancellationToken cancellationToken
    )
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);
        string repeatedCalendar = await message.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        string firstUid = GetCalendarUid(firstCalendar);
        string repeatedUid = GetCalendarUid(repeatedCalendar);
        await Assert.That(repeatedUid).IsEqualTo(firstUid);
    }

    private static string GetCalendarUid(string calendar)
    {
        return calendar.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .Single(line => line.StartsWith("UID:", StringComparison.Ordinal));
    }

    private async ValueTask FirstAccountCannotDownloadCancelledBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Arrange
        CancelBookingCommand command = new(bookingId);

        //Act
        using HttpResponseMessage cancelMessage = await thisApp.HttpClient.SendCancelBooking(command, cancellationToken);
        using HttpResponseMessage downloadMessage = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);

        //Assert
        await Assert.That(cancelMessage.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That(downloadMessage.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    private async ValueTask<BookingDto> FirstAccountBooksPaidRoomAsync(
        Guid roomId,
        CancellationToken cancellationToken
    )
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

    private async ValueTask FirstAccountCannotDownloadUnpaidBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    private async ValueTask FirstAccountPaysAndDownloadsBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand payCommand = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookingId).Generate();

        //Act
        using HttpResponseMessage payMessage = await thisApp.HttpClient.SendPayForBooking(payCommand, cancellationToken);
        using HttpResponseMessage downloadMessage = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);
        string calendar = await downloadMessage.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(payMessage.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That(downloadMessage.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(calendar.Contains($"UID:{bookingId:D}")).IsTrue();
    }

    private async ValueTask SecondAccountCannotDownloadFirstAccountsBookingAsync(
        StorylineAccounts accounts,
        Guid bookingId,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.AuthenticateAsAsync(accounts.SecondAccount.User, accounts.SecondAccount.Password, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(bookingId, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    private async ValueTask RestoreRoomStatesAsync(StorylineRooms rooms, CancellationToken cancellationToken)
    {
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity freeRoom = await db.Rooms.SingleAsync(room => room.Id == rooms.FreeRoom.Id, cancellationToken);
            RoomEntity paidRoom = await db.Rooms.SingleAsync(room => room.Id == rooms.PaidRoom.Id, cancellationToken);
            freeRoom.IsFree = rooms.OriginalFreeRoomState;
            paidRoom.IsFree = rooms.OriginalPaidRoomState;
            await db.SaveChangesAsync(cancellationToken);
        });
    }

    private static CreateBookingCommand CreateBooking(Guid roomId)
    {
        return new CreateBookingCommand(new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd));
    }
}
