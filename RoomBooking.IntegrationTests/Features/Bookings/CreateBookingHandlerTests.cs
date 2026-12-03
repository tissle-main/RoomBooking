using RoomBooking.Testing;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class CreateBookingHandlerTests(AppFixture thisApp)
{
    /// <summary>How long a new booking of a paid room is held for payment.</summary>
    private static readonly TimeSpan PaymentHold = TimeSpan.FromMinutes(15);

    private async ValueTask<(UserEntity User, Guid RoomId)> AddUserAndPaidRoomAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        return (user, roomId);
    }

    private async ValueTask<BookingEntity> CreateAndReadStoredBookingAsync(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        (HttpResponseMessage message, BookingDto? booking) = await thisApp.HttpClient.SendCreateBookingAndReadAsync(command, cancellationToken);
        using(message)
        {
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
        BookingEntity stored = await thisApp.ExecuteDbContextAsync(async db => await db.Bookings.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(BookingDto.FromSource(stored)).IsEquivalentTo(booking);
        await Assert.That(stored.Title).IsEqualTo(command.Title);
        await Assert.That(stored.StartTime).IsEqualTo(command.StartTime.ToUniversalTime());
        await Assert.That(stored.EndTime).IsEqualTo(command.EndTime.ToUniversalTime());
        await Assert.That(stored.PaymentTime).IsNull();
        return stored;
    }

    [Test]
    public async ValueTask Handler_ShouldCreateBookingWithoutPayment_WhenRoomIsFree(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;
        CreateBookingCommand command = TestCommands.CreateBooking(roomId);

        //Act
        BookingEntity stored = await CreateAndReadStoredBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(stored.UserId).IsEqualTo(user.Id);
        await Assert.That(stored.PaymentState).IsEqualTo(BookingPaymentState.NotRequired);
    }

    [Test]
    public async ValueTask Handler_ShouldCreateBookingWaitingForPayment_WhenRoomIsPaid(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(roomId);
        DateTime beforeCreate = DateTime.UtcNow;

        //Act
        BookingEntity stored = await CreateAndReadStoredBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(stored.UserId).IsEqualTo(user.Id);
        await Assert.That(stored.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(stored.PendingPaymentExpireAt)
            .IsGreaterThanOrEqualTo(beforeCreate.Add(PaymentHold))
            .And.IsLessThanOrEqualTo(DateTime.UtcNow.Add(PaymentHold));
    }

    /// <summary>The existing booking is 10:00–11:00; the offsets move the start and end of the new one.</summary>
    [Test]
    [Arguments(0, 0)]       //same period
    [Arguments(30, 30)]     //starts inside, ends after
    [Arguments(-30, -30)]   //starts before, ends inside
    [Arguments(15, -15)]    //inside the existing booking
    [Arguments(-15, 15)]    //covers the existing booking
    public async ValueTask Handler_ShouldFail_WhenPeriodOverlapsExistingBooking(
        int startOffsetMinutes,
        int endOffsetMinutes,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        (UserEntity user, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        await thisApp.AddBookingAsync(TestBookings.Create(roomId, user.Id), cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(
            roomId,
            TestBookings.DefaultStart.AddMinutes(startOffsetMinutes),
            TestBookings.DefaultEnd.AddMinutes(endOffsetMinutes)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    [Arguments(-60)]    //ends when the existing booking starts
    [Arguments(60)]     //starts when the existing booking ends
    public async ValueTask Handler_ShouldCreateBooking_WhenPeriodIsAdjacentToExistingBooking(int offsetMinutes, CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        await thisApp.AddBookingAsync(TestBookings.Create(roomId, user.Id), cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(
            roomId,
            TestBookings.DefaultStart.AddMinutes(offsetMinutes),
            TestBookings.DefaultEnd.AddMinutes(offsetMinutes)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    [Arguments(BookingPaymentState.NotRequired)]
    [Arguments(BookingPaymentState.PaymentSucceded)]
    [Arguments(BookingPaymentState.PendingPayment)]
    public async ValueTask Handler_ShouldFail_WhenExistingBookingHoldsThePeriod(BookingPaymentState existingPaymentState, CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, user.Id, paymentState: existingPaymentState, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(roomId), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    [Arguments(BookingPaymentState.PendingPayment, false)]  //payment hold expired
    [Arguments(BookingPaymentState.PaymentFailed, false)]
    [Arguments(BookingPaymentState.NotRequired, true)]      //cancelled
    public async ValueTask Handler_ShouldCreateBooking_WhenExistingBookingNoLongerHoldsThePeriod(
        BookingPaymentState existingPaymentState,
        bool existingCancelled,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        (UserEntity user, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        await thisApp.AddBookingAsync(
            TestBookings.Create(
                roomId,
                user.Id,
                paymentState: existingPaymentState,
                pendingPaymentExpiresAt: TestBookings.ExpiredPaymentAt,
                cancelled: existingCancelled
            ),
            cancellationToken
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(roomId), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenRoomNotFound(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(Guid.NewGuid()), cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(Guid.NewGuid());

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Each validation rule is checked by the validator unit tests; this only checks that the endpoint runs the validator.
    /// </summary>
    [Test]
    public async ValueTask Handler_ShouldFail_WhenCommandIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        (_, Guid roomId) = await AddUserAndPaidRoomAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(roomId, title: string.Empty);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }
}
