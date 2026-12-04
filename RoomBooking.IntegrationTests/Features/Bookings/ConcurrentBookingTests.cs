using System.Net;
using System.Net.Http.Headers;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

/// <summary>
/// RB-09: many employees try to book the same room at the same moment. Each request comes from its own user and its own client,
/// all are released together, and they go either to one Web API instance or alternate between the two instances that share the
/// database. Whatever the timing, a room holds at most one active booking for any moment.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class ConcurrentBookingTests(AppFixture thisApp)
{
    #region Static
    private const int RequestCount = 20;

    private static readonly DateTimeOffset At1000 = TestBookings.DefaultStart;
    private static readonly DateTimeOffset At1030 = At1000.AddMinutes(30);
    private static readonly DateTimeOffset At1100 = At1000.AddHours(1);
    private static readonly DateTimeOffset At1130 = At1000.AddMinutes(90);
    private static readonly DateTimeOffset At1200 = At1000.AddHours(2);
    #endregion

    public enum Instances
    {
        /// <summary>Every request goes to the first Web API instance.</summary>
        One,
        /// <summary>Even requests go to the first instance, odd ones to the second.</summary>
        Both
    }

    private sealed record RaceResult(HttpStatusCode Status, string Body, CreateBookingCommand Command);

    /// <summary>
    /// Registers <paramref name="count"/> users and logs each one in through a client of their own, on the instance it will send
    /// its booking from. The login also opens the client's connection, so the race itself does not wait for connections.
    /// </summary>
    private async ValueTask<HttpClient[]> LoginUsersAsync(int count, Instances instances, CancellationToken cancellationToken)
    {
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(count, cancellationToken);
        HttpClient[] clients = new HttpClient[count];
        for(int index = 0; index < count; index++)
        {
            HttpClient client = thisApp.CreateWebApiHttpClient(instances == Instances.Both ? index % 2 : 0);
            LoginUserCommand login = TestCommands.LoginUser(users[index].User.Email!, users[index].Password);
            (HttpResponseMessage message, LoginUserResponse? response) = await client.SendLoginUserAndReadAsync(login, cancellationToken);
            using(message)
            {
                await message.ShouldHaveStatusAsync(HttpStatusCode.OK);
            }
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response!.AccessToken);
            clients[index] = client;
        }
        return clients;
    }

    /// <summary>Sends <c>commands[i]</c> from <c>clients[i]</c>, all released at the same moment, and waits for every answer.</summary>
    private static async ValueTask<RaceResult[]> RaceAsync(HttpClient[] clients, CreateBookingCommand[] commands, CancellationToken cancellationToken)
    {
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<RaceResult>[] requests = clients.Select(async (client, index) =>
        {
            await start.Task;
            using HttpResponseMessage message = await client.SendCreateBookingAsync(commands[index], cancellationToken);
            return new RaceResult(message.StatusCode, await message.Content.ReadAsStringAsync(cancellationToken), commands[index]);
        }).ToArray();
        start.SetResult();
        return await Task.WhenAll(requests);
    }

    private async ValueTask<RaceResult[]> RaceAsync(Instances instances, Func<int, CreateBookingCommand> commandFor, CancellationToken cancellationToken)
    {
        HttpClient[] clients = await LoginUsersAsync(RequestCount, instances, cancellationToken);
        try
        {
            CreateBookingCommand[] commands = Enumerable.Range(0, RequestCount).Select(commandFor).ToArray();
            return await RaceAsync(clients, commands, cancellationToken);
        }
        finally
        {
            foreach(HttpClient client in clients)
            {
                client.Dispose();
            }
        }
    }

    /// <summary>Every answer is either a success or the overlap conflict: no 500 from a deadlock or a timeout.</summary>
    private static async ValueTask ShouldBeSuccessOrOverlapAsync(RaceResult[] results)
    {
        foreach(RaceResult result in results)
        {
            bool isOverlap = result.Status == HttpStatusCode.Conflict && result.Body.Contains(BookingErrors.BookingOverlapsErrorCode);
            await Assert.That(result.Status == HttpStatusCode.OK || isOverlap)
                .IsTrue()
                .Because($"a request returned {(int)result.Status} {result.Status}: {result.Body}");
        }
    }

    /// <summary>The stored bookings that hold a period now, as the Web API counts them (independent of the HTTP answers).</summary>
    private async ValueTask<BookingEntity[]> ReadActiveBookingsAsync(CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        return await thisApp.ExecuteDbContextAsync(async db => await db.Bookings.AsNoTracking()
            .Where(b => !b.Cancelled
                        && (b.PaymentState == BookingPaymentState.NotRequired
                            || b.PaymentState == BookingPaymentState.PaymentSucceded
                            || (b.PaymentState == BookingPaymentState.PendingPayment && b.PendingPaymentExpireAt > now)))
            .ToArrayAsync(cancellationToken));
    }

    private static async ValueTask ShouldNotOverlapAsync(BookingEntity[] bookings)
    {
        foreach(BookingEntity first in bookings)
        {
            BookingEntity? overlapping = bookings.FirstOrDefault(second => second.Id != first.Id
                                                                           && second.RoomId == first.RoomId
                                                                           && first.StartTime < second.EndTime
                                                                           && first.EndTime > second.StartTime);
            await Assert.That(overlapping).IsNull()
                .Because($"booking {first.Id} ({first.StartTime:t}–{first.EndTime:t}) overlaps {overlapping?.Id} in room {first.RoomId}");
        }
    }

    [Test]
    [Arguments(Instances.One, true)]
    [Arguments(Instances.Both, true)]
    [Arguments(Instances.One, false)]
    [Arguments(Instances.Both, false)]
    public async ValueTask CreateBooking_ShouldAcceptOneOfTwentyRequests_WhenAllRequestTheSameSlot(
        Instances instances,
        bool isFreeRoom,
        CancellationToken cancellationToken
    )
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFreeRoom, cancellationToken)).Id;

        //Act
        RaceResult[] results = await RaceAsync(instances, _ => TestCommands.CreateBooking(roomId, At1000, At1100), cancellationToken);

        //Assert
        await ShouldBeSuccessOrOverlapAsync(results);
        await Assert.That(results.Count(r => r.Status == HttpStatusCode.OK)).IsEqualTo(1);
        await Assert.That(results.Count(r => r.Status == HttpStatusCode.Conflict)).IsEqualTo(RequestCount - 1);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Length).IsEqualTo(1);
        int emails = await thisApp.ExecuteDbContextAsync(async db => await db.EmailOutbox.CountAsync(cancellationToken));
        await Assert.That(emails).IsEqualTo(isFreeRoom ? 1 : 0);
    }

    /// <summary>Half of the requests ask for 10:00–11:00, half for 10:30–11:30: only one of all twenty gets the room.</summary>
    [Test]
    [Arguments(Instances.One)]
    [Arguments(Instances.Both)]
    public async ValueTask CreateBooking_ShouldAcceptOneRequest_WhenPeriodsPartlyOverlap(Instances instances, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;

        //Act
        RaceResult[] results = await RaceAsync(
            instances,
            index => index % 2 == 0 ? TestCommands.CreateBooking(roomId, At1000, At1100) : TestCommands.CreateBooking(roomId, At1030, At1130),
            cancellationToken
        );

        //Assert
        await ShouldBeSuccessOrOverlapAsync(results);
        await Assert.That(results.Count(r => r.Status == HttpStatusCode.OK)).IsEqualTo(1);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Length).IsEqualTo(1);
    }

    /// <summary>Half of the requests ask for 10:00–11:00, half for 11:00–12:00: the periods only touch, so one of each wins.</summary>
    [Test]
    [Arguments(Instances.One)]
    [Arguments(Instances.Both)]
    public async ValueTask CreateBooking_ShouldAcceptBothPeriods_WhenPeriodsAreAdjacent(Instances instances, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;

        //Act
        RaceResult[] results = await RaceAsync(
            instances,
            index => index % 2 == 0 ? TestCommands.CreateBooking(roomId, At1000, At1100) : TestCommands.CreateBooking(roomId, At1100, At1200),
            cancellationToken
        );

        //Assert
        await ShouldBeSuccessOrOverlapAsync(results);
        RaceResult[] accepted = results.Where(r => r.Status == HttpStatusCode.OK).ToArray();
        await Assert.That(accepted.Length).IsEqualTo(2);
        await Assert.That(accepted.Count(r => r.Command.StartTime == At1000)).IsEqualTo(1);
        await Assert.That(accepted.Count(r => r.Command.StartTime == At1100)).IsEqualTo(1);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Length).IsEqualTo(2);
        await ShouldNotOverlapAsync(active);
    }

    /// <summary>Half of the requests ask for one room, half for another, at the same time: each room gets one booking.</summary>
    [Test]
    [Arguments(Instances.One)]
    [Arguments(Instances.Both)]
    public async ValueTask CreateBooking_ShouldAcceptOneRequestPerRoom_WhenRoomsDiffer(Instances instances, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        Guid firstRoomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;
        Guid secondRoomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;

        //Act
        RaceResult[] results = await RaceAsync(
            instances,
            index => TestCommands.CreateBooking(index % 2 == 0 ? firstRoomId : secondRoomId, At1000, At1100),
            cancellationToken
        );

        //Assert
        await ShouldBeSuccessOrOverlapAsync(results);
        RaceResult[] accepted = results.Where(r => r.Status == HttpStatusCode.OK).ToArray();
        await Assert.That(accepted.Length).IsEqualTo(2);
        await Assert.That(accepted.Select(r => r.Command.RoomId).Distinct().Count()).IsEqualTo(2);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Select(b => b.RoomId).Order().ToArray()).IsEquivalentTo(new[] { firstRoomId, secondRoomId }.Order().ToArray());
    }
}
