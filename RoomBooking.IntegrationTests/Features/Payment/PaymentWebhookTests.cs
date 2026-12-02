using System.Net;
using Bogus;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;

namespace RoomBooking.IntegrationTests.Features.Payment;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PaymentWebhookTests(AppFixture thisApp)
{
    private static DateTimeOffset BookingStart { get; } = new(2030, 2, 1, 10, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset BookingEnd { get; } = new(2030, 2, 1, 11, 0, 0, TimeSpan.Zero);
    private static DateTime ActivePaymentExpiresAt { get; } = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed record class StartedPayment(Guid BookingId, PayForBookingResponse Payment);

    private sealed record class PaymentState(
        BookingPaymentState BookingState,
        DateTime? PaymentTime,
        PaymentAttemptStatus[] AttemptStatuses,
        int EventCount,
        int OutboxCount
    );

    [Test]
    public async ValueTask SignedSuccess_ShouldConfirmBooking(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(state.PaymentTime).IsNotNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.EventCount).IsEqualTo(1);
        await Assert.That(state.OutboxCount).IsEqualTo(1);
    }

    [Test]
    public async ValueTask SignedFailure_ShouldRecordFailedAttempt(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        SimulatorDelivery delivery = await thisApp.SimulateAsync("fail", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PaymentFailed);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Failed]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask RedeliveredSuccess_AfterApiRestart_ShouldChangeNothing(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);
        PaymentState before = await GetStateAsync(started.BookingId, cancellationToken);

        await thisApp.RestartWebApiAsync(cancellationToken);
        SimulatorDelivery redelivery = await thisApp.SimulateAsync("redeliver", started.Payment.ProviderPaymentId, cancellationToken);
        SimulatorDelivery secondSuccess = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(redelivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(redelivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Duplicate);
        await Assert.That(secondSuccess.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(secondSuccess.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Ignored);
        PaymentState after = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(after.BookingState).IsEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(after.PaymentTime).IsEqualTo(before.PaymentTime);
        await Assert.That(after.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(after.OutboxCount).IsEqualTo(1);
    }

    [Test]
    public async ValueTask LateFailure_ShouldNotOverrideSuccess(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        SimulatorDelivery lateFailure = await thisApp.SimulateAsync("late-fail", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(lateFailure.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(lateFailure.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Ignored);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.EventCount).IsEqualTo(2);
        await Assert.That(state.OutboxCount).IsEqualTo(1);
    }

    [Test]
    public async ValueTask InvalidSignature_ShouldNotChangeBooking(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken, invalidSignature: true);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.Unauthorized);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    [Test]
    public async ValueTask MissingSignature_ShouldNotChangeBooking(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        PaymentWebhookEvent webhookEvent = new($"evt_{Guid.NewGuid():N}", started.Payment.ProviderPaymentId, PaymentWebhookEventTypes.Succeeded, DateTimeOffset.UtcNow);
        using HttpRequestMessage request = new(HttpMethod.Post, PaymentWebhookEndpoint.UrlPath)
        {
            Content = JsonContent.Create(webhookEvent)
        };
        request.Headers.Add(PaymentWebhookHeaders.Timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        request.Headers.Add(PaymentWebhookHeaders.Signature, $"{PaymentWebhookHeaders.SignaturePrefix}{new string('0', 64)}");

        using HttpResponseMessage response = await thisApp.HttpClient.SendAsync(request, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    [Test]
    public async ValueTask UnknownPayment_ShouldNotChangeBookings(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        SimulatorDelivery delivery = await thisApp.SimulateUnknownPaymentAsync(cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.NotFound);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    [Test]
    public async ValueTask SuccessForCancelledBooking_ShouldNotConfirmIt(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == started.BookingId, cancellationToken);
            booking.Cancelled = true;
            await db.SaveChangesAsync(cancellationToken);
        });

        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask SuccessAfterHoldExpired_ShouldNotConfirmBooking(CancellationToken cancellationToken)
    {
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == started.BookingId, cancellationToken);
            booking.PendingPaymentExpireAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(cancellationToken);
        });

        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
    }

    private async ValueTask<StartedPayment> StartPaymentAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken, min: 1, max: 1);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db => await db.Rooms.Select(r => r.Id).FirstAsync(cancellationToken));
        List<BookingEntity> bookings = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(BookingStart, BookingEnd).WithUserId(user.Id)
                .WithPaymentState(BookingPaymentState.PendingPayment)
                .WithPendingPaymentExpiresAt(ActivePaymentExpiresAt)
                .SeedDatabaseAsync(db, cancellationToken, min: 1, max: 1);
        });
        PayForBookingCommand command = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookings[0].Id).Generate();

        using HttpResponseMessage response = await thisApp.HttpClient.SendPayForBooking(command, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        PayForBookingResponse payment = (await response.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await Assert.That((await GetStateAsync(bookings[0].Id, cancellationToken)).BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        return new StartedPayment(bookings[0].Id, payment);
    }

    private async ValueTask<PaymentState> GetStateAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId, cancellationToken);
            PaymentAttemptStatus[] statuses = await db.PaymentAttempts.Where(a => a.BookingId == bookingId)
                .OrderBy(a => a.CreatedAt).Select(a => a.Status).ToArrayAsync(cancellationToken);
            int events = await db.PaymentWebhookEvents.CountAsync(e => e.PaymentAttempt!.BookingId == bookingId, cancellationToken);
            int outbox = await db.EmailOutbox.CountAsync(cancellationToken);
            return new PaymentState(booking.PaymentState, booking.PaymentTime, statuses, events, outbox);
        });
    }

    private async ValueTask AssertUnchangedAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        PaymentState state = await GetStateAsync(bookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Pending]);
        await Assert.That(state.EventCount).IsEqualTo(0);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
    }
}
