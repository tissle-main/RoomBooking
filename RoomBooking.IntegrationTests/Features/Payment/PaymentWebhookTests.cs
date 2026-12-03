using System.Net;
using System.Text.Json;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;

namespace RoomBooking.IntegrationTests.Features.Payment;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PaymentWebhookTests(AppFixture thisApp)
{
    /// <summary>Support address from the AppHost's appsettings.Testing.json.</summary>
    private const string SupportAddress = "support@example.test";

    private sealed record class StartedPayment(Guid BookingId, PayForBookingResponse Payment);

    private sealed record class PaymentState(
        BookingPaymentState BookingState,
        DateTime? PaymentTime,
        PaymentAttemptStatus[] AttemptStatuses,
        int EventCount,
        int OutboxCount,
        int SupportOutboxCount
    );

    [Test]
    public async ValueTask SignedSuccess_ShouldConfirmBooking(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(state.PaymentTime).IsNotNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.EventCount).IsEqualTo(1);
        await Assert.That(state.OutboxCount).IsEqualTo(1);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask SignedFailure_ShouldRecordFailedAttempt(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("fail", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PaymentFailed);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Failed]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask FailureAfterHoldExpired_ShouldNotNotifySupport(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await ExpireHoldAsync(started.BookingId, cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("fail", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Failed]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask RedeliveredSuccess_AfterApiRestart_ShouldChangeNothing(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);
        PaymentState before = await GetStateAsync(started.BookingId, cancellationToken);

        //Act
        await thisApp.RestartWebApiAsync(cancellationToken);
        SimulatorDelivery redelivery = await thisApp.SimulateAsync("redeliver", started.Payment.ProviderPaymentId, cancellationToken);
        SimulatorDelivery secondSuccess = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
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
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Act
        SimulatorDelivery lateFailure = await thisApp.SimulateAsync("late-fail", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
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
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken, invalidSignature: true);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.Unauthorized);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    /// <summary>A request that does not come from the provider: well-formed headers, but a signature made without the secret.</summary>
    [Test]
    public async ValueTask ForgedSignature_ShouldNotChangeBooking(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        using HttpRequestMessage request = CreateSuccessWebhookRequest(started);
        request.Headers.Add(PaymentWebhookHeaders.Timestamp, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        request.Headers.Add(PaymentWebhookHeaders.Signature, $"{PaymentWebhookHeaders.SignaturePrefix}{new string('0', 64)}");

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendAsync(request, cancellationToken);

        //Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    [Test]
    public async ValueTask MissingSignatureHeaders_ShouldNotChangeBooking(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        using HttpRequestMessage request = CreateSuccessWebhookRequest(started);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendAsync(request, cancellationToken);

        //Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    /// <summary>A success event for the started payment, without signature headers.</summary>
    private static HttpRequestMessage CreateSuccessWebhookRequest(StartedPayment started)
    {
        PaymentWebhookEvent webhookEvent = new($"evt_{Guid.NewGuid():N}", started.Payment.ProviderPaymentId, PaymentWebhookEventTypes.Succeeded, DateTimeOffset.UtcNow);
        return new HttpRequestMessage(HttpMethod.Post, PaymentWebhookEndpoint.UrlPath)
        {
            Content = JsonContent.Create(webhookEvent)
        };
    }

    [Test]
    public async ValueTask UnknownPayment_ShouldNotChangeBookings(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateUnknownPaymentAsync(cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.NotFound);
        await AssertUnchangedAsync(started.BookingId, cancellationToken);
    }

    [Test]
    public async ValueTask SuccessForCancelledBooking_ShouldNotConfirmIt(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == started.BookingId, cancellationToken);
            booking.Cancelled = true;
            await db.SaveChangesAsync(cancellationToken);
        });

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(0);
    }

    [Test]
    public async ValueTask SuccessAfterHoldExpired_ShouldNotConfirmBookingAndNotifySupport(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await ExpireHoldAsync(started.BookingId, cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(1);

        (Guid attemptId, DateTime receivedAt) = await thisApp.ExecuteDbContextAsync(async db =>
        {
            PaymentWebhookEventEntity webhookEvent = await db.PaymentWebhookEvents.AsNoTracking()
                .SingleAsync(e => e.PaymentAttempt!.BookingId == started.BookingId, cancellationToken);
            return (webhookEvent.PaymentAttemptId, webhookEvent.ReceivedAt);
        });
        string expectedReceivedAt = DateTime.SpecifyKind(receivedAt, DateTimeKind.Utc).ToString("O");
        JsonElement message = await thisApp.WaitForEmailAsync(SupportAddress, SupportEmailFactory.LatePaymentSubject, cancellationToken, started.BookingId.ToString());
        string body = await thisApp.GetEmailTextAsync(message, cancellationToken);
        await Assert.That(body).Contains($"ID бронювання: {started.BookingId}");
        await Assert.That(body).Contains($"ID спроби оплати: {attemptId}");
        await Assert.That(body).Contains($"ID платежу в провайдера: {started.Payment.ProviderPaymentId}");
        await Assert.That(body).Contains($"Підтвердження отримано (UTC): {expectedReceivedAt}");
    }

    /// <summary>The first payment failed, another user took the period, and then a retried payment of the first booking succeeded.</summary>
    [Test]
    public async ValueTask SuccessAfterPeriodWasTaken_ShouldNotConfirmBookingAndNotifySupport(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        BookingEntity booking = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == started.BookingId, cancellationToken)
        );
        (UserEntity otherUser, _) = await thisApp.AddUserAsync(cancellationToken);
        await thisApp.AddBookingAsync(
            TestBookings.Create(booking.RoomId, otherUser.Id, booking.StartTime, booking.EndTime, BookingPaymentState.PaymentSucceded),
            cancellationToken
        );

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.PaymentTime).IsNull();
        await Assert.That(state.AttemptStatuses).IsEquivalentTo([PaymentAttemptStatus.Succeeded]);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(1);
        JsonElement message = await thisApp.WaitForEmailAsync(SupportAddress, SupportEmailFactory.SlotTakenPaymentSubject, cancellationToken, started.BookingId.ToString());
        string body = await thisApp.GetEmailTextAsync(message, cancellationToken);
        await Assert.That(body).Contains($"ID платежу в провайдера: {started.Payment.ProviderPaymentId}");
    }

    [Test]
    public async ValueTask LateSuccess_Repeated_ShouldLeaveOneSupportEmailInMailpit(CancellationToken cancellationToken)
    {
        //Arrange
        StartedPayment started = await StartPaymentAsync(cancellationToken);
        await ExpireHoldAsync(started.BookingId, cancellationToken);
        await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);
        await thisApp.WaitForEmailAsync(SupportAddress, SupportEmailFactory.LatePaymentSubject, cancellationToken, started.BookingId.ToString());

        //Act
        SimulatorDelivery redelivery = await thisApp.SimulateAsync("redeliver", started.Payment.ProviderPaymentId, cancellationToken);
        SimulatorDelivery secondSuccess = await thisApp.SimulateAsync("succeed", started.Payment.ProviderPaymentId, cancellationToken);
        await thisApp.WaitForOutboxDeliveredAsync(cancellationToken);

        //Assert
        await Assert.That(redelivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Duplicate);
        await Assert.That(secondSuccess.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Ignored);
        PaymentState state = await GetStateAsync(started.BookingId, cancellationToken);
        await Assert.That(state.BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(state.OutboxCount).IsEqualTo(0);
        await Assert.That(state.SupportOutboxCount).IsEqualTo(1);
        IReadOnlyList<JsonElement> messages = await thisApp.FindEmailsAsync(
            SupportAddress, SupportEmailFactory.LatePaymentSubject, started.BookingId.ToString(), cancellationToken
        );
        await Assert.That(messages).Count().IsEqualTo(1);
    }

    private async ValueTask ExpireHoldAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == bookingId, cancellationToken);
            booking.PendingPaymentExpireAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(cancellationToken);
        });
    }

    private async ValueTask<StartedPayment> StartPaymentAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        using HttpResponseMessage response = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        PayForBookingResponse payment = (await response.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await Assert.That((await GetStateAsync(seededBooking.Id, cancellationToken)).BookingState).IsEqualTo(BookingPaymentState.PendingPayment);
        return new StartedPayment(seededBooking.Id, payment);
    }

    private async ValueTask<PaymentState> GetStateAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == bookingId, cancellationToken);
            PaymentAttemptStatus[] statuses = await db.PaymentAttempts.Where(a => a.BookingId == bookingId)
                .OrderBy(a => a.CreatedAt).Select(a => a.Status).ToArrayAsync(cancellationToken);
            int events = await db.PaymentWebhookEvents.CountAsync(e => e.PaymentAttempt!.BookingId == bookingId, cancellationToken);
            int outbox = await db.EmailOutbox.CountAsync(e => e.Recipient != SupportAddress, cancellationToken);
            int supportOutbox = await db.EmailOutbox.CountAsync(e => e.Recipient == SupportAddress, cancellationToken);
            return new PaymentState(booking.PaymentState, booking.PaymentTime, statuses, events, outbox, supportOutbox);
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
        await Assert.That(state.SupportOutboxCount).IsEqualTo(0);
    }
}
