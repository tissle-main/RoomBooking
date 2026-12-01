using System.Net;
using Bogus;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;
using RoomBooking.WebAPI.Features.Bookings.Dtos;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class DownloadBookingCalendarHandlerTests(AppFixture thisApp)
{
    private static readonly DateTimeOffset StartTime = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EndTime = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);

    private async ValueTask<BookingEntity> AddBookingAsync(
        UserEntity user,
        BookingPaymentState paymentState,
        bool cancelled,
        CancellationToken cancellationToken,
        Guid? roomId = null
    )
    {
        Guid bookingRoomId = roomId ?? await thisApp.ExecuteDbContextAsync(async db =>
            await db.Rooms.Select(room => room.Id).FirstAsync(cancellationToken));
        BookingEntity booking = new Faker<BookingEntity>().Valid(bookingRoomId)
            .WithUserId(user.Id)
            .WithBookingPeriod(StartTime, EndTime)
            .WithPaymentState(paymentState)
            .Generate();
        booking.Title = "Planning, meeting\r\nSecond line";
        booking.Cancelled = cancelled;
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.Bookings.AddAsync(booking, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return booking;
    }

    [Test]
    [Arguments(BookingPaymentState.NotRequired)]
    [Arguments(BookingPaymentState.PaymentSucceded)]
    public async ValueTask Handler_ShouldDownloadCalendar_WhenBookingIsEligible(
        BookingPaymentState paymentState,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        (Guid roomId, string originalRoomName) = await thisApp.ExecuteDbContextAsync(async db =>
        {
            var room = await db.Rooms.FirstAsync(cancellationToken);
            string previousName = room.Name;
            room.Name = "Room, 1\nNorth wing";
            await db.SaveChangesAsync(cancellationToken);
            return (room.Id, previousName);
        });
        BookingEntity booking = await AddBookingAsync(user, paymentState, false, cancellationToken, roomId);

        try
        {
            //Act
            using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(booking.Id, cancellationToken);
            string calendar = await message.Content.ReadAsStringAsync(cancellationToken);
            using HttpResponseMessage repeatedMessage = await thisApp.HttpClient.SendDownloadBookingCalendar(booking.Id, cancellationToken);
            string repeatedCalendar = await repeatedMessage.Content.ReadAsStringAsync(cancellationToken);

            //Assert
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(message.Content.Headers.ContentType?.MediaType).IsEqualTo("text/calendar");
            await Assert.That(message.Content.Headers.ContentDisposition?.FileName).IsEqualTo($"booking-{booking.Id}.ics");
            await Assert.That(calendar.Contains($"UID:{booking.Id:D}")).IsTrue();
            await Assert.That(repeatedCalendar.Contains($"UID:{booking.Id:D}")).IsTrue();
            await Assert.That(calendar.Contains("DESCRIPTION:")).IsFalse();
            await Assert.That(calendar.Contains("SUMMARY:Planning\\, meeting\\nSecond line")).IsTrue();
            await Assert.That(calendar.Contains("LOCATION:Room\\, 1\\nNorth wing")).IsTrue();
            await Assert.That(calendar.Contains("DTSTART:20300101T100000Z")).IsTrue();
            await Assert.That(calendar.Contains("DTEND:20300101T110000Z")).IsTrue();
        }
        finally
        {
            await thisApp.ExecuteDbContextAsync(async db =>
            {
                var room = await db.Rooms.SingleAsync(entity => entity.Id == roomId, cancellationToken);
                room.Name = originalRoomName;
                await db.SaveChangesAsync(cancellationToken);
            });
        }
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(Guid.NewGuid(), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingBelongsToAnotherUser(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2)).ToArray();
        BookingEntity booking = await AddBookingAsync(users[0].User, BookingPaymentState.NotRequired, false, cancellationToken);
        await thisApp.AuthenticateAsAsync(users[1].User, users[1].Password, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(booking.Id, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingDoesNotExist(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(Guid.NewGuid(), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    [Arguments(BookingPaymentState.PendingPayment, false)]
    [Arguments(BookingPaymentState.PaymentFailed, false)]
    [Arguments(BookingPaymentState.NotRequired, true)]
    [Arguments(BookingPaymentState.PaymentSucceded, true)]
    public async ValueTask Handler_ShouldFail_WhenBookingIsNotDownloadable(
        BookingPaymentState paymentState,
        bool cancelled,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        BookingEntity booking = await AddBookingAsync(user, paymentState, cancelled, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendar(booking.Id, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }
}
