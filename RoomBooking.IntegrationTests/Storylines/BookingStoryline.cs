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
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

namespace RoomBooking.IntegrationTests.BookingStoryline;

[DependsOn<RoomSeedingTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class BookingStoryline(AppFixture thisApp)
{
    private static DateTimeOffset BookingStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);

    private sealed record StorylineAccounts(
        (UserEntity User, string Password) FirstAccount,
        (UserEntity User, string Password) SecondAccount,
        Guid RoomId
    );

    private sealed record StorylineBooking(StorylineAccounts Accounts, BookingEntity FirstBooking);

    [Test]
    public async ValueTask Run(CancellationToken cancellationToken)
    {
        StorylineAccounts accounts = await CreateAccountsAndGetFreeRoomAsync(cancellationToken);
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
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2))
            .OrderBy(account => account.User.Email)
            .ToArray();
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.OrderBy(room => room.Name).FirstAsync(cancellationToken);
            room.IsFree = true;
            await db.SaveChangesAsync(cancellationToken);
            return room.Id;
        });
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);

        //Assert
        await Assert.That(users.Length).IsEqualTo(2);
        await Assert.That(roomId).IsNotEqualTo(Guid.Empty);
        return new StorylineAccounts(users[0], users[1], roomId);
    }

    private async ValueTask<StorylineBooking> BookAsFirstAccountAsync(
        StorylineAccounts accounts,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CreateBookingCommand command = CreateBooking(accounts.RoomId, BookingStart, BookingEnd);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);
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
        await Assert.That(firstBooking.StartTime).IsEqualTo(BookingStart);
        await Assert.That(firstBooking.EndTime).IsEqualTo(BookingEnd);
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
        (HttpResponseMessage message, IBookingDto[]? bookings) = await thisApp.HttpClient.SendGetActiveBookings2(query, cancellationToken);
        using(message)
        {
            //Assert
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
            await Assert.That(bookings).IsNotNull();
            await Assert.That(bookings!.Length).IsEqualTo(1);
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
        CreateBookingCommand command = CreateBooking(
            storyline.Accounts.RoomId,
            BookingStart.AddMinutes(30),
            BookingEnd.AddMinutes(30)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    private async ValueTask SecondAccountCanBookAdjacentPeriodAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CreateBookingCommand command = CreateBooking(
            storyline.Accounts.RoomId,
            BookingEnd,
            BookingEnd.AddHours(1)
        );

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBooking(command, cancellationToken);

        //Assert
        await Assert.That(message.IsSuccessStatusCode).IsTrue();
    }

    private async ValueTask SecondAccountCannotCancelFirstAccountBookingAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        CancelBookingCommand command = new(storyline.FirstBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendCancelBooking(command, cancellationToken);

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
        using HttpResponseMessage cancelMessage = await thisApp.HttpClient.SendCancelBooking(cancelCommand, cancellationToken);
        await thisApp.AuthenticateAsAsync(
            storyline.Accounts.SecondAccount.User,
            storyline.Accounts.SecondAccount.Password,
            cancellationToken
        );
        using HttpResponseMessage bookingMessage = await thisApp.HttpClient.SendCreateBooking(
            CreateBooking(storyline.Accounts.RoomId, BookingStart, BookingEnd),
            cancellationToken
        );

        //Assert
        await Assert.That(cancelMessage.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That(bookingMessage.IsSuccessStatusCode).IsTrue();
    }

    private async ValueTask FirstBookingRemainsCancelledInDatabaseAsync(
        StorylineBooking storyline,
        CancellationToken cancellationToken
    )
    {
        //Arrange

        //Act
        BookingEntity? booking = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.Bookings.SingleOrDefaultAsync(entity => entity.Id == storyline.FirstBooking.Id, cancellationToken);
        });

        //Assert
        await Assert.That(booking).IsNotNull();
        await Assert.That(booking!.Cancelled).IsTrue();
    }

    private static CreateBookingCommand CreateBooking(Guid roomId, DateTimeOffset start, DateTimeOffset end)
    {
        return new CreateBookingCommand(new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(start, end));
    }
}
