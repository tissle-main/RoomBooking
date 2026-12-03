using System.Net;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

namespace RoomBooking.IntegrationTests.Storylines;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class BookingStoryline(AppFixture thisApp)
{
    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount,
        Guid RoomId
    );

    private sealed record StorylineBooking(StorylineAccounts Accounts, BookingEntity FirstBooking);

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        //Arrange
        StorylineAccounts accounts = await CreateAccountsAndGetFreeRoomAsync(cancellationToken);

        //Act and assert: each step checks its own result
        StorylineBooking storyline = await BookAsFirstAccountAsync(accounts, cancellationToken);
        await SecondAccountSeesOnlyBookingPeriodAsync(storyline, cancellationToken);
        await SecondAccountCannotBookOverlappingPeriodAsync(storyline, cancellationToken);
        await SecondAccountCanBookAdjacentPeriodAsync(storyline, cancellationToken);
        await SecondAccountCannotCancelFirstAccountBookingAsync(storyline, cancellationToken);
        await FirstAccountCancelsAndSecondAccountBooksSamePeriodAsync(storyline, cancellationToken);
        await FirstBookingRemainsCancelledInDatabaseAsync(storyline, cancellationToken);
    }

    private async ValueTask<StorylineAccounts> CreateAccountsAndGetFreeRoomAsync(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        await Assert.That(roomId).IsNotEqualTo(Guid.Empty);
        return new StorylineAccounts(users[0], users[1], roomId);
    }

    private async ValueTask<StorylineBooking> BookAsFirstAccountAsync(
        StorylineAccounts accounts,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CreateBookingCommand command = TestCommands.CreateBooking(accounts.RoomId, TestBookings.DefaultStart, TestBookings.DefaultEnd);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);
        BookingDto? booking = message.IsSuccessStatusCode
            ? await message.Content.ReadFromJsonAsync<BookingDto>(cancellationToken)
            : null;

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(booking).IsNotNull();
        BookingEntity firstBooking = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Bookings.SingleAsync(entity => entity.Id == booking!.Id, cancellationToken);
        });
        await Assert.That(firstBooking.StartTime).IsEqualTo(TestBookings.DefaultStart);
        await Assert.That(firstBooking.EndTime).IsEqualTo(TestBookings.DefaultEnd);
        return new StorylineBooking(accounts, firstBooking);
    }

    private async ValueTask SecondAccountSeesOnlyBookingPeriodAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.AuthenticateAsAsync(
            storyline.Accounts.SecondAccount.User,
            storyline.Accounts.SecondAccount.Password,
            cancellationToken
        );
        GetActiveBookingsQuery query = new(
            storyline.Accounts.RoomId,
            DateOnly.FromDateTime(storyline.FirstBooking.StartTime.UtcDateTime)
        );

        //Act
        (HttpResponseMessage message, IBookingDto[]? bookings) = await thisApp.HttpClient.SendGetActiveBookingsAndReadAsync(query, cancellationToken);
        using(message)
        {
            //Assert
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(bookings).IsNotNull();
            await Assert.That(bookings!).Count().IsEqualTo(1);
            await Assert.That(bookings.OfType<BookingDto>().ToArray()).IsEmpty();
            await Assert.That(bookings.OfType<BookingPeriodDto>().ToArray()).IsEquivalentTo(
                [BookingPeriodDto.FromSource(storyline.FirstBooking)]
            );
        }
    }

    private async ValueTask SecondAccountCannotBookOverlappingPeriodAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CreateBookingCommand command = TestCommands.CreateBooking(
            storyline.Accounts.RoomId,
            TestBookings.DefaultStart.AddMinutes(30),
            TestBookings.DefaultEnd.AddMinutes(30)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    private async ValueTask SecondAccountCanBookAdjacentPeriodAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CreateBookingCommand command = TestCommands.CreateBooking(
            storyline.Accounts.RoomId,
            TestBookings.DefaultEnd,
            TestBookings.DefaultEnd.AddHours(1)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    private async ValueTask SecondAccountCannotCancelFirstAccountBookingAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CancelBookingCommand command = new(storyline.FirstBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    private async ValueTask FirstAccountCancelsAndSecondAccountBooksSamePeriodAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.AuthenticateAsAsync(
            storyline.Accounts.FirstAccount.User,
            storyline.Accounts.FirstAccount.Password,
            cancellationToken
        );
        CancelBookingCommand cancelCommand = new(storyline.FirstBooking.Id);

        //Act
        using HttpResponseMessage cancelMessage = await thisApp.HttpClient.SendCancelBookingAsync(cancelCommand, cancellationToken);
        await thisApp.AuthenticateAsAsync(
            storyline.Accounts.SecondAccount.User,
            storyline.Accounts.SecondAccount.Password,
            cancellationToken
        );
        using HttpResponseMessage bookingMessage = await thisApp.HttpClient.SendCreateBookingAsync(
            TestCommands.CreateBooking(storyline.Accounts.RoomId, TestBookings.DefaultStart, TestBookings.DefaultEnd),
            cancellationToken
        );

        //Assert
        await Assert.That(cancelMessage.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That(bookingMessage.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    private async ValueTask FirstBookingRemainsCancelledInDatabaseAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Act
        BookingEntity? booking = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Bookings.SingleOrDefaultAsync(entity => entity.Id == storyline.FirstBooking.Id, cancellationToken);
        });

        //Assert
        await Assert.That(booking).IsNotNull();
        await Assert.That(booking!.Cancelled).IsTrue();
    }
}
