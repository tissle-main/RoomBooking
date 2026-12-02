using Bogus;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayForBookingHandlerTests(AppFixture thisApp)
{
    private static Faker Faker { get; } = new();
    private static DateTimeOffset BookingStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);
    private static DateTime ExpiredPaymentAt { get; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static DateTime ActivePaymentExpiresAt { get; } = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Test]
    public async ValueTask Handler_ShouldStartPayment_AndLeaveBookingPending(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd).WithUserId(user.Id)
                .WithPaymentState(BookingPaymentState.PendingPayment)
                .WithPendingPaymentExpiresAt(ActivePaymentExpiresAt)
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);
        PayForBookingResponse? response = await message.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        await Assert.That(response).IsNotNull();
        await Assert.That(string.IsNullOrWhiteSpace(response!.ProviderPaymentId)).IsFalse();
        await Assert.That(response.Status).IsEqualTo(PaymentAttemptStatus.Pending);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
            await Assert.That(booking.PaymentTime).IsNull();

            PaymentAttemptEntity attempt = await db.PaymentAttempts.SingleAsync(a => a.BookingId == command.BookingId, cancellationToken);
            await Assert.That(attempt.Id).IsEqualTo(response.AttemptId);
            await Assert.That(attempt.ProviderPaymentId).IsEqualTo(response.ProviderPaymentId);
            await Assert.That(attempt.Status).IsEqualTo(PaymentAttemptStatus.Pending);
            await Assert.That(attempt.Currency).IsEqualTo(command.Currency);
        });
        int outboxCount = await thisApp.ExecuteDbContextAsync(async db => await db.EmailOutbox.CountAsync(cancellationToken));
        await Assert.That(outboxCount).IsEqualTo(0);

        using HttpResponseMessage repeatedPaymentMessage = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);
        await Assert.That(repeatedPaymentMessage.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        int attemptCount = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attemptCount).IsEqualTo(1);
    }

    [Test]
    public async ValueTask Handler_ShouldAllowNewAttempt_AfterFailedAttempt(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd).WithUserId(user.Id)
                .WithPaymentState(BookingPaymentState.PendingPayment)
                .WithPendingPaymentExpiresAt(ActivePaymentExpiresAt)
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();
        using HttpResponseMessage firstMessage = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);
        PayForBookingResponse first = (await firstMessage.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await thisApp.SimulateAsync("fail", first.ProviderPaymentId, cancellationToken);

        using HttpResponseMessage secondMessage = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(secondMessage.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == command.BookingId, cancellationToken);
            await Assert.That(booking.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
            PaymentAttemptStatus[] statuses = await db.PaymentAttempts.Where(a => a.BookingId == command.BookingId)
                .OrderBy(a => a.CreatedAt).Select(a => a.Status).ToArrayAsync(cancellationToken);
            await Assert.That(statuses).IsEquivalentTo([PaymentAttemptStatus.Failed, PaymentAttemptStatus.Pending]);
        });
    }

    [Test]
    [Arguments(BookingPaymentState.PendingPayment)]
    [Arguments(BookingPaymentState.PaymentFailed)]
    public async ValueTask Handler_ShouldFail_WhenPaymentExpirationHasPassed(BookingPaymentState paymentState, CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd).WithUserId(user.Id)
                .WithPaymentState(paymentState)
                .WithPendingPaymentExpiresAt(ExpiredPaymentAt)
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity? booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            await Assert.That(booking).IsNotNull();
            await Assert.That(booking!.PaymentState).IsEqualTo(paymentState);
            await Assert.That(booking.PaymentTime).IsNull();
            int attempts = await db.PaymentAttempts.CountAsync(a => a.BookingId == command.BookingId, cancellationToken);
            await Assert.That(attempts).IsEqualTo(0);
        });
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenUserIsUnauthorized(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingNotFound(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingBelongsToAnotherUser(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = (await thisApp.AddUsers2Async(cancellationToken, min: 2, max: 2)).ToArray();
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithUserId(users[0].User.Id)
                .WithPaymentState(BookingPaymentState.PendingPayment).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        await thisApp.AuthenticateAsAsync(users[1].User, users[1].Password, cancellationToken);
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    [Arguments(BookingPaymentState.NotRequired)]
    [Arguments(BookingPaymentState.PaymentSucceded)]
    public async ValueTask Handler_ShouldFail_WhenBookingCannotBePaid(BookingPaymentState paymentState, CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithUserId(user.Id)
                .WithPaymentState(paymentState).SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingIsCancelled(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithUserId(user.Id)
                .WithPaymentState(BookingPaymentState.PendingPayment).Cancelled().SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenPriceIsNegative(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken);
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithNegativePrice().Generate();

        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);

        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }
}
