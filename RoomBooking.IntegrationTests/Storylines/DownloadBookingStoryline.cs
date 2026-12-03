using System.Net;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Storylines;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class DownloadBookingStoryline(AppFixture thisApp)
{
    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount
    );

    private sealed record StorylineRooms(RoomEntity FreeRoom, RoomEntity PaidRoom);

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        //Arrange
        StorylineRooms rooms = await AddRoomsAsync(cancellationToken);
        StorylineAccounts accounts = await CreateAccountsAsync(cancellationToken);

        //Act and assert: each step checks its own result
        BookingDto freeBooking = await FirstAccountBooksFreeRoomAsync(rooms.FreeRoom.Id, cancellationToken);
        string firstCalendar = await FirstAccountDownloadsBookingAsync(freeBooking.Id, cancellationToken);
        await FirstAccountDownloadsSameBookingAgainAsync(freeBooking.Id, firstCalendar, cancellationToken);
        await FirstAccountCannotDownloadCancelledBookingAsync(freeBooking.Id, cancellationToken);

        BookingDto paidBooking = await FirstAccountBooksPaidRoomAsync(rooms.PaidRoom.Id, cancellationToken);
        await FirstAccountCannotDownloadUnpaidBookingAsync(paidBooking.Id, cancellationToken);
        await FirstAccountPaysAndDownloadsBookingAsync(paidBooking.Id, cancellationToken);
        await SecondAccountCannotDownloadFirstAccountsBookingAsync(accounts, paidBooking.Id, cancellationToken);
    }

    private async ValueTask<StorylineRooms> AddRoomsAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        RoomEntity freeRoom = await thisApp.AddRoomAsync(isFree: true, cancellationToken);
        RoomEntity paidRoom = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        return new StorylineRooms(freeRoom, paidRoom);
    }

    private async ValueTask<StorylineAccounts> CreateAccountsAsync(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);

        //Act
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        return new StorylineAccounts(users[0], users[1]);
    }

    private async ValueTask<BookingDto> FirstAccountBooksFreeRoomAsync(
        Guid roomId,
        CancellationToken cancellationToken
    )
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
            await Assert.That(entity!.PaymentState).IsEqualTo(BookingPaymentState.NotRequired);
        });
        return booking!;
    }

    private async ValueTask<string> FirstAccountDownloadsBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);
        string calendar = await message.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(calendar).Contains($"UID:{bookingId:D}");
        return calendar;
    }

    private async ValueTask FirstAccountDownloadsSameBookingAgainAsync(
        Guid bookingId,
        string firstCalendar,
        CancellationToken cancellationToken
    )
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);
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
        using HttpResponseMessage cancelMessage = await thisApp.HttpClient.SendCancelBookingAsync(command, cancellationToken);
        using HttpResponseMessage downloadMessage = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);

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

    private async ValueTask FirstAccountCannotDownloadUnpaidBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    private async ValueTask FirstAccountPaysAndDownloadsBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        //Arrange
        PayForBookingCommand payCommand = TestCommands.PayForBooking(bookingId);

        //Act
        await thisApp.PayAndSucceedAsync(payCommand, cancellationToken);
        using HttpResponseMessage downloadMessage = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);
        string calendar = await downloadMessage.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(downloadMessage.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(calendar).Contains($"UID:{bookingId:D}");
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
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(bookingId, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }
}
