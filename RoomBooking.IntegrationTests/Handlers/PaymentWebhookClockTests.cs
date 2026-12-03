using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Email.Options;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs the webhook handler in the test process with a <see cref="FakeTimeProvider"/>: a success that arrives one second
/// before the payment hold ends confirms the booking, one that arrives when it ends goes to support for a refund.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PaymentWebhookClockTests(AppFixture thisApp)
{
    private const string SupportAddress = "support@example.test";
    private static DateTime HoldEnd { get; } = TestClock.Start.UtcDateTime.AddMinutes(15);

    [Test]
    public async ValueTask Success_ShouldConfirmBookingAtCurrentTime_WhileHoldIsActive(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd.AddSeconds(-1));

        //Act
        ErrorOr<PaymentWebhookResponse> result = await HandleSuccessAsync(attempt, clock, cancellationToken);

        //Assert
        await Assert.That(result.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        BookingEntity booking = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().SingleAsync(item => item.Id == attempt.BookingId, cancellationToken));
        await Assert.That(booking.PaymentState).IsEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(booking.PaymentTime).IsEqualTo(clock.UtcNow());
        await Assert.That(await GetSupportEmailsAsync(cancellationToken)).IsEmpty();
    }

    [Test]
    public async ValueTask Success_ShouldNotConfirmBookingAndNotifySupport_WhenHoldEndsNow(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd);

        //Act
        ErrorOr<PaymentWebhookResponse> result = await HandleSuccessAsync(attempt, clock, cancellationToken);

        //Assert
        await Assert.That(result.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        BookingEntity booking = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().SingleAsync(item => item.Id == attempt.BookingId, cancellationToken));
        await Assert.That(booking.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(booking.PaymentTime).IsNull();
        EmailOutboxEntity[] supportEmails = await GetSupportEmailsAsync(cancellationToken);
        await Assert.That(supportEmails).Count().IsEqualTo(1);
        await Assert.That(supportEmails[0].CreatedAt).IsEqualTo(clock.UtcNow());
    }

    /// <summary>A booking waiting for payment until <see cref="HoldEnd"/>, with a payment attempt the provider has accepted.</summary>
    private async ValueTask<PaymentAttemptEntity> AddPendingPaymentAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(room.Id, user.Id, paymentState: BookingPaymentState.PendingPayment, pendingPaymentExpiresAt: HoldEnd),
            cancellationToken
        );
        PaymentAttemptEntity attempt = new()
        {
            BookingId = booking.Id,
            Amount = TestCommands.Price,
            Currency = TestCommands.Currency,
            Status = PaymentAttemptStatus.Pending,
            ProviderPaymentId = $"pay_{Guid.NewGuid():N}",
            CreatedAt = TestClock.Start.UtcDateTime
        };
        new CurrencyConversion(
            TestCommands.Price, TestCommands.Currency, "EUR", 0.02m, TestExchangeRateProvider.RateDate,
            TestExchangeRateProvider.SourceName, CurrencyConversion.Calculate(TestCommands.Price, 0.02m)
        ).ApplyTo(attempt);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.PaymentAttempts.AddAsync(attempt, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return attempt;
    }

    private async ValueTask<ErrorOr<PaymentWebhookResponse>> HandleSuccessAsync(
        PaymentAttemptEntity attempt,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        HandlePaymentWebhookCommand command = new($"evt_{Guid.NewGuid():N}", attempt.ProviderPaymentId!, PaymentWebhookEventTypes.Succeeded, clock.GetUtcNow());
        await using AppDbContext db = thisApp.CreateDbContext();
        HandlePaymentWebhookHandler handler = new(
            db,
            new BookingEmailFactory(clock),
            new SupportEmailFactory(clock),
            MsOptions.Create(new SupportEmailOptions { Address = SupportAddress }),
            clock,
            NullLogger<HandlePaymentWebhookHandler>.Instance
        );
        return await handler.Handle(command, cancellationToken);
    }

    private async ValueTask<EmailOutboxEntity[]> GetSupportEmailsAsync(CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.AsNoTracking().Where(item => item.Recipient == SupportAddress).ToArrayAsync(cancellationToken));
    }
}
