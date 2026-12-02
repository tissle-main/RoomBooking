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
    private async ValueTask<Guid> AddPaidRoomAsync(CancellationToken cancellationToken)
    {
        return (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
    }

    [Test]
    [Arguments(true, BookingPaymentState.NotRequired)]
    [Arguments(false, BookingPaymentState.PendingPayment)]
    public async ValueTask Handler_ShouldCreateBooking(bool roomIsFree, BookingPaymentState expectedPaymentState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(roomIsFree, cancellationToken)).Id;
        CreateBookingCommand command = TestCommands.CreateBooking(roomId);
        DateTime beforeCreate = DateTime.UtcNow;

        //Act
        (HttpResponseMessage message, BookingDto? booking) = await thisApp.HttpClient.SendCreateBookingAndReadAsync(command, cancellationToken);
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
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = await AddPaidRoomAsync(cancellationToken);
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, user.Id),
            cancellationToken
        );
        var command = TestCommands.CreateBooking(booking.RoomId) with
        {
            StartTime = booking.StartTime.AddMinutes(minutesOffset),
            EndTime = booking.EndTime.AddMinutes(minutesOffset)
        };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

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
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = await AddPaidRoomAsync(cancellationToken);
        BookingEntity existingBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(
                roomId,
                user.Id,
                TestBookings.DefaultStart,
                TestBookings.DefaultEnd,
                existingPaymentState,
                existingPaymentIsExpired ? TestBookings.ExpiredPaymentAt : TestBookings.ActivePaymentExpiresAt
            ),
            cancellationToken
        );
        var command = TestCommands.CreateBooking(roomId) with
        {
            StartTime = existingBooking.StartTime,
            EndTime = existingBooking.EndTime
        };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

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
        CreateBookingCommand command = TestCommands.CreateBooking(Guid.NewGuid());

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenTitleIsEmpty(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = await AddPaidRoomAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(roomId) with { Title = string.Empty };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenTitleIsTooLarge(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = await AddPaidRoomAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(roomId) with { Title = new string('a', BookingEntityConstaints.TitleMaxLength + 1) };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingPeriodIsInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = await AddPaidRoomAsync(cancellationToken);
        CreateBookingCommand command = TestCommands.CreateBooking(roomId, start: TestBookings.DefaultEnd, end: TestBookings.DefaultStart);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }
}