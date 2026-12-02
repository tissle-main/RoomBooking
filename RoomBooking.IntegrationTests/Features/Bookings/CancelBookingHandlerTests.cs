using RoomBooking.Testing;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class CancelBookingHandlerTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Handler_CancelBooking(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        Guid bookingId = seededBooking.Id;
        CancelBookingCommand command = new(bookingId);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking.Cancelled).IsTrue();
        });
    }

    [Test]
    [Arguments(BookingPaymentState.PendingPayment)]
    [Arguments(BookingPaymentState.PaymentFailed)]
    public async ValueTask Handler_ShouldFail_WhenBookingPaymentHasExpired(BookingPaymentState paymentState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken, paymentState, TestBookings.ExpiredPaymentAt);
        CancelBookingCommand command = new(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.Cancelled).IsFalse();
        });
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(new CancelBookingCommand(Guid.NewGuid()), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingBelongsToAnotherUser(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity seededBooking = await thisApp.AddBookingAsync(TestBookings.Create(roomId, users[0].User.Id), cancellationToken);
        await thisApp.AuthenticateAsAsync(users[1].User, users[1].Password, cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(new CancelBookingCommand(seededBooking.Id), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == seededBooking.Id, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.Cancelled).IsFalse();
        });
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingNotFound(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        await thisApp.AddBookingAsync(TestBookings.Create(roomId, user.Id), cancellationToken);
        CancelBookingCommand command = new(Guid.NewGuid());

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }
}