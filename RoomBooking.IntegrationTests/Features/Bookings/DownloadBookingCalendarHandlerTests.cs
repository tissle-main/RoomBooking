using System.Net;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;
using RoomBooking.WebAPI.Features.Bookings.Dtos;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class DownloadBookingCalendarHandlerTests(AppFixture thisApp)
{
    private async ValueTask<BookingEntity> AddBookingAsync(
        UserEntity user,
        BookingPaymentState paymentState,
        bool cancelled,
        CancellationToken cancellationToken,
        Guid? roomId = null
    )
    {
        Guid bookingRoomId = roomId ?? (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity booking = TestBookings.Create(bookingRoomId, user.Id, paymentState: paymentState, cancelled: cancelled);
        return await thisApp.AddBookingAsync(booking, cancellationToken);
    }

    /// <summary>
    /// The calendar format (escaping, UTC times, no description) is checked by BookingCalendarServiceTests;
    /// this checks the HTTP response and that the stored booking and its room reach the calendar.
    /// </summary>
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
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: paymentState == BookingPaymentState.NotRequired, cancellationToken, name: "Room 1");
        BookingEntity booking = await AddBookingAsync(user, paymentState, false, cancellationToken, room.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(booking.Id, cancellationToken);
        string calendar = await message.Content.ReadAsStringAsync(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(message.Content.Headers.ContentType?.MediaType).IsEqualTo("text/calendar");
        await Assert.That(message.Content.Headers.ContentDisposition?.FileName).IsEqualTo($"booking-{booking.Id}.ics");
        await Assert.That(calendar).Contains($"UID:{booking.Id:D}");
        await Assert.That(calendar).Contains($"SUMMARY:{TestBookings.Title}");
        await Assert.That(calendar).Contains($"LOCATION:{room.Name}");
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(Guid.NewGuid(), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingBelongsToAnotherUser(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        BookingEntity booking = await AddBookingAsync(users[0].User, BookingPaymentState.NotRequired, false, cancellationToken);
        await thisApp.AuthenticateAsAsync(users[1].User, users[1].Password, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(booking.Id, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingDoesNotExist(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(Guid.NewGuid(), cancellationToken);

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
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        BookingEntity booking = await AddBookingAsync(user, paymentState, cancelled, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendDownloadBookingCalendarAsync(booking.Id, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }
}
