using System.Net;
using System.Text.Json;
using RoomBooking.WebAPI.Features.Payment;
using System.Diagnostics;
using System.Net.Http.Headers;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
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

    /// <summary>
    /// Holds the same update lock on the room's row that <c>CreateBooking</c> takes, in a transaction of the test process, as a
    /// stuck or very slow request would. Dispose the returned transaction to release it.
    /// </summary>
    private async ValueTask<(AppDbContext Db, IDbContextTransaction Transaction)> LockRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        AppDbContext db = thisApp.CreateDbContext();
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT [Id] FROM [Rooms] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {roomId}", cancellationToken);
        return (db, transaction);
    }

    [Test]
    public async ValueTask CreateBooking_ShouldReturnRoomBusy_WhenRoomIsLockedLongerThanTimeout(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;
        CreateBookingCommand command = TestCommands.CreateBooking(roomId, At1000, At1100);
        (AppDbContext db, IDbContextTransaction transaction) = await LockRoomAsync(roomId, cancellationToken);
        HttpStatusCode status;
        string body;
        TimeSpan waited;
        try
        {
            //Act
            Stopwatch stopwatch = Stopwatch.StartNew();
            using HttpResponseMessage message = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);
            waited = stopwatch.Elapsed;
            status = message.StatusCode;
            body = await message.Content.ReadAsStringAsync(cancellationToken);
        }
        finally
        {
            await transaction.DisposeAsync();
            await db.DisposeAsync();
        }

        //Assert
        await Assert.That(status).IsEqualTo(HttpStatusCode.Conflict).Because(body);
        await Assert.That(body).Contains(BookingErrors.BookingRoomBusyErrorCode);
        await Assert.That(waited).IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(RoomLock.TimeoutMilliseconds) - TimeSpan.FromMilliseconds(500));
        int bookings = await thisApp.ExecuteDbContextAsync(async context => await context.Bookings.CountAsync(cancellationToken));
        await Assert.That(bookings).IsEqualTo(0);

        //Once the lock is released, the same request goes through.
        using HttpResponseMessage retry = await thisApp.HttpClient.SendCreateBookingAsync(command, cancellationToken);
        await retry.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Test]
    public async ValueTask CreateBooking_ShouldWaitForLock_WhenRoomIsLockedShorterThanTimeout(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: true, cancellationToken)).Id;
        (AppDbContext db, IDbContextTransaction transaction) = await LockRoomAsync(roomId, cancellationToken);

        //Act
        Task<HttpResponseMessage> request = thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(roomId, At1000, At1100), cancellationToken).AsTask();
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        bool finishedWhileLocked = request.IsCompleted;
        await transaction.DisposeAsync();
        await db.DisposeAsync();
        using HttpResponseMessage message = await request;

        //Assert
        await Assert.That(finishedWhileLocked).IsFalse();
        await message.ShouldHaveStatusAsync(HttpStatusCode.OK);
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

    #region Paying again and the success webhook take the period under the same lock
    /// <summary>
    /// A booking whose payment failed: its period is released, but its hold is still active, so its owner may pay again and a late
    /// success of its payment may still confirm it. <c>thisApp.HttpClient</c> is logged in as its owner.
    /// </summary>
    private async ValueTask<BookingEntity> AddFailedBookingAsync(CancellationToken cancellationToken)
    {
        (_, BookingEntity booking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken, BookingPaymentState.PaymentFailed);
        return booking;
    }

    /// <summary>
    /// A booking whose payment was accepted by the provider and then marked failed, so its period is released while the provider can
    /// still report success. Returns the booking and the provider's payment id.
    /// </summary>
    private async ValueTask<(BookingEntity Booking, string ProviderPaymentId)> AddFailedBookingWithProviderPaymentAsync(CancellationToken cancellationToken)
    {
        (_, BookingEntity booking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);
        await message.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        PayForBookingResponse payment = (await message.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity stored = await db.Bookings.SingleAsync(b => b.Id == booking.Id, cancellationToken);
            stored.PaymentState = BookingPaymentState.PaymentFailed;
            await db.SaveChangesAsync(cancellationToken);
        });
        return (booking, payment.ProviderPaymentId);
    }

    /// <summary>
    /// Plays a <c>CreateBooking</c> of another user that has taken the room's lock and found the period free: while the test holds
    /// the lock, <paramref name="request"/> is started; a second later the test saves its booking for the same period and commits.
    /// A request that checks the period under the same lock waits and then sees that booking; one that does not finishes while the
    /// room is locked and takes the period too.
    /// </summary>
    private async ValueTask<(bool FinishedWhileLocked, T Result)> RunWhileCreateBookingHoldsRoomAsync<T>(
        BookingEntity booking,
        Func<Task<T>> request,
        CancellationToken cancellationToken
    )
    {
        (UserEntity otherUser, _) = await thisApp.AddUserAsync(cancellationToken);
        (AppDbContext db, IDbContextTransaction transaction) = await LockRoomAsync(booking.RoomId, cancellationToken);
        try
        {
            Task<T> running = request();
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            bool finishedWhileLocked = running.IsCompleted;
            await db.Bookings.AddAsync(
                TestBookings.Create(
                    booking.RoomId, otherUser.Id, booking.StartTime, booking.EndTime,
                    BookingPaymentState.PendingPayment, TestBookings.ActivePaymentExpiresAt
                ),
                cancellationToken
            );
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (finishedWhileLocked, await running);
        }
        finally
        {
            await transaction.DisposeAsync();
            await db.DisposeAsync();
        }
    }

    [Test]
    public async ValueTask PayAgain_ShouldWaitForRoomLockAndReturnSlotTaken_WhenCreateBookingTakesPeriod(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        BookingEntity booking = await AddFailedBookingAsync(cancellationToken);

        //Act
        (bool finishedWhileLocked, HttpResponseMessage message) = await RunWhileCreateBookingHoldsRoomAsync(
            booking,
            () => thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken).AsTask(),
            cancellationToken
        );

        //Assert
        using(message)
        {
            await Assert.That(finishedWhileLocked).IsFalse();
            await message.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
            await Assert.That(await message.Content.ReadAsStringAsync(cancellationToken)).Contains(BookingErrors.BookingSlotTakenErrorCode);
        }
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity stored = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.Id, cancellationToken);
            await Assert.That(stored.PaymentState).IsEqualTo(BookingPaymentState.PaymentFailed);
            await Assert.That(await db.PaymentAttempts.CountAsync(a => a.BookingId == booking.Id, cancellationToken)).IsEqualTo(0);
        });
        await ShouldNotOverlapAsync(await ReadActiveBookingsAsync(cancellationToken));
    }

    [Test]
    public async ValueTask SuccessWebhook_ShouldWaitForRoomLockAndNotConfirm_WhenCreateBookingTakesPeriod(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (BookingEntity booking, string providerPaymentId) = await AddFailedBookingWithProviderPaymentAsync(cancellationToken);

        //Act
        (bool finishedWhileLocked, SimulatorDelivery delivery) = await RunWhileCreateBookingHoldsRoomAsync(
            booking,
            () => thisApp.SimulateAsync("succeed", providerPaymentId, cancellationToken).AsTask(),
            cancellationToken
        );

        //Assert
        await Assert.That(finishedWhileLocked).IsFalse();
        await delivery.ShouldHaveWebhookStatusAsync(HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity stored = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.Id, cancellationToken);
            await Assert.That(stored.PaymentState).IsEqualTo(BookingPaymentState.PaymentFailed);
            await Assert.That(stored.PaymentTime).IsNull();
            PaymentAttemptStatus[] statuses = await db.PaymentAttempts.Where(a => a.BookingId == booking.Id)
                .Select(a => a.Status).ToArrayAsync(cancellationToken);
            await Assert.That(statuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
            int refundRequests = await db.EmailOutbox.CountAsync(e => e.Subject == SupportEmailFactory.SlotTakenPaymentSubject, cancellationToken);
            await Assert.That(refundRequests).IsEqualTo(1);
        });
        await ShouldNotOverlapAsync(await ReadActiveBookingsAsync(cancellationToken));
    }

    /// <summary>
    /// Sends 19 <c>CreateBooking</c> requests for the period of <paramref name="booking"/> from users of their own, and
    /// <paramref name="other"/> at the same moment; returns the create answers and the answer of <paramref name="other"/>.
    /// </summary>
    private async ValueTask<(RaceResult[] Creates, T Other)> RaceCreatesWithAsync<T>(
        Instances instances,
        BookingEntity booking,
        Func<Task<T>> other,
        CancellationToken cancellationToken
    )
    {
        HttpClient[] clients = await LoginUsersAsync(RequestCount - 1, instances, cancellationToken);
        try
        {
            CreateBookingCommand command = TestCommands.CreateBooking(booking.RoomId, booking.StartTime, booking.EndTime);
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<RaceResult>[] creates = clients.Select(async client =>
            {
                await start.Task;
                using HttpResponseMessage message = await client.SendCreateBookingAsync(command, cancellationToken);
                return new RaceResult(message.StatusCode, await message.Content.ReadAsStringAsync(cancellationToken), command);
            }).ToArray();
            Task<T> otherTask = Task.Run(async () =>
            {
                await start.Task;
                return await other();
            }, cancellationToken);
            start.SetResult();
            return (await Task.WhenAll(creates), await otherTask);
        }
        finally
        {
            foreach(HttpClient client in clients)
            {
                client.Dispose();
            }
        }
    }

    [Test]
    [Arguments(Instances.One)]
    [Arguments(Instances.Both)]
    public async ValueTask PayAgain_ShouldLeaveOneActiveBooking_WhenRacingCreateBookingForSamePeriod(Instances instances, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        BookingEntity booking = await AddFailedBookingAsync(cancellationToken);

        //Act
        (RaceResult[] creates, (HttpStatusCode payStatus, string payBody)) = await RaceCreatesWithAsync(
            instances,
            booking,
            async () =>
            {
                using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);
                return (message.StatusCode, await message.Content.ReadAsStringAsync(cancellationToken));
            },
            cancellationToken
        );

        //Assert
        await ShouldBeSuccessOrOverlapAsync(creates);
        bool isPayAccepted = payStatus == HttpStatusCode.Accepted;
        bool isSlotTaken = payStatus == HttpStatusCode.Conflict && payBody.Contains(BookingErrors.BookingSlotTakenErrorCode);
        await Assert.That(isPayAccepted || isSlotTaken).IsTrue().Because($"pay returned {(int)payStatus} {payStatus}: {payBody}");
        await Assert.That(creates.Count(r => r.Status == HttpStatusCode.OK)).IsEqualTo(isPayAccepted ? 0 : 1);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Length).IsEqualTo(1);
        await Assert.That(active[0].Id == booking.Id).IsEqualTo(isPayAccepted);
    }

    [Test]
    [Arguments(Instances.One)]
    [Arguments(Instances.Both)]
    public async ValueTask SuccessWebhook_ShouldLeaveOneActiveBooking_WhenRacingCreateBookingForSamePeriod(Instances instances, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (BookingEntity booking, string providerPaymentId) = await AddFailedBookingWithProviderPaymentAsync(cancellationToken);

        //Act
        (RaceResult[] creates, SimulatorDelivery delivery) = await RaceCreatesWithAsync(
            instances,
            booking,
            () => thisApp.SimulateAsync("succeed", providerPaymentId, cancellationToken).AsTask(),
            cancellationToken
        );

        //Assert
        await ShouldBeSuccessOrOverlapAsync(creates);
        await delivery.ShouldHaveWebhookStatusAsync(HttpStatusCode.OK);
        BookingEntity[] active = await ReadActiveBookingsAsync(cancellationToken);
        await Assert.That(active.Length).IsEqualTo(1);
        bool isConfirmed = active[0].Id == booking.Id;
        await Assert.That(creates.Count(r => r.Status == HttpStatusCode.OK)).IsEqualTo(isConfirmed ? 0 : 1);
        int refundRequests = await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.CountAsync(e => e.Subject == SupportEmailFactory.SlotTakenPaymentSubject, cancellationToken)
        );
        await Assert.That(refundRequests).IsEqualTo(isConfirmed ? 0 : 1);
    }
    #endregion

    #region RB-05: one provider payment for parallel pay requests through both instances
    /// <summary>A client of <paramref name="instance"/> logged in as <paramref name="user"/>. The caller disposes it.</summary>
    private async ValueTask<HttpClient> LoginAsync(UserEntity user, string password, int instance, CancellationToken cancellationToken)
    {
        HttpClient client = thisApp.CreateWebApiHttpClient(instance);
        (HttpResponseMessage message, LoginUserResponse? response) = await client.SendLoginUserAndReadAsync(
            TestCommands.LoginUser(user.Email!, password), cancellationToken
        );
        using(message)
        {
            await message.ShouldHaveStatusAsync(HttpStatusCode.OK);
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response!.AccessToken);
        return client;
    }

    private sealed record class SimulatorPayment(string PaymentId, string Reference);

    /// <summary>
    /// A double click spread over both Web API instances: the requests take turns on the room's lock, and every one that finds the
    /// attempt still without a provider id calls the provider with the attempt's id as the idempotency key, at nearly the same moment.
    /// The provider registers one payment, and every accepted request answers with it.
    /// </summary>
    [Test]
    public async ValueTask PayForBooking_ShouldRegisterOneProviderPayment_WhenRequestsComeThroughBothInstances(CancellationToken cancellationToken)
    {
        //Arrange
        const int requestCount = 10;
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, string password) = await thisApp.AddUserAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, user.Id, paymentState: BookingPaymentState.PendingPayment, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );
        HttpClient[] clients = new HttpClient[requestCount];
        for(int index = 0; index < requestCount; index++)
        {
            clients[index] = await LoginAsync(user, password, index % 2, cancellationToken);
        }

        (HttpStatusCode Status, string Body)[] results;
        try
        {
            //Act
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<(HttpStatusCode, string)>[] requests = clients.Select(async client =>
            {
                await start.Task;
                using HttpResponseMessage message = await client.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);
                return (message.StatusCode, await message.Content.ReadAsStringAsync(cancellationToken));
            }).ToArray();
            start.SetResult();
            results = await Task.WhenAll(requests);
        }
        finally
        {
            foreach(HttpClient client in clients)
            {
                client.Dispose();
            }
        }

        //Assert
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db =>
            await db.PaymentAttempts.AsNoTracking().SingleAsync(a => a.BookingId == booking.Id, cancellationToken));
        await Assert.That(attempt.ProviderPaymentId).IsNotNull();
        foreach((HttpStatusCode status, string body) in results)
        {
            bool isSamePayment = status == HttpStatusCode.Accepted && body.Contains(attempt.ProviderPaymentId!);
            bool isInProgress = status == HttpStatusCode.Conflict && body.Contains(PaymentErrors.PaymentInProgressErrorCode);
            await Assert.That(isSamePayment || isInProgress).IsTrue().Because($"a request returned {(int)status} {status}: {body}");
        }
        SimulatorPayment[] providerPayments = (await thisApp.PaymentSimulatorHttpClient.GetFromJsonAsync<SimulatorPayment[]>(
            "/payments", JsonSerializerOptions.Web, cancellationToken
        ))!;
        SimulatorPayment[] forAttempt = providerPayments.Where(p => p.Reference == attempt.Id.ToString()).ToArray();
        await Assert.That(forAttempt.Select(p => p.PaymentId).ToArray()).IsEquivalentTo([attempt.ProviderPaymentId!]);
    }
    #endregion
}
