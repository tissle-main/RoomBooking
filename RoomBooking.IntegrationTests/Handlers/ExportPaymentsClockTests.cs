using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using TUnit.Assertions.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Email.Options;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment.Export;
using RoomBooking.WebAPI.Features.Payment.Webhook;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs the webhook handler and the export handler in the test process with a <see cref="FakeTimeProvider"/>, so a payment can be
/// confirmed at an exact moment: the export day is the UTC day of the first <c>payment.succeeded</c>, and midnight starts a new day.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class ExportPaymentsClockTests(AppFixture thisApp)
{
    private static DateOnly Day { get; } = new(2030, 1, 1);
    private static DateTime Midnight { get; } = Day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    [Test]
    public async ValueTask SuccessAtMidnight_ShouldBelongToNewDay(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);

        //Act
        await HandleAsync(attempt, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", TestClock.At(Midnight), cancellationToken);

        //Assert
        await Assert.That(await ExportAsync(Day, cancellationToken)).IsEmpty();
        PaymentExportRow[] newDay = await ExportAsync(Day.AddDays(1), cancellationToken);
        await Assert.That(newDay.Select(row => row.PaymentId)).IsEquivalentTo([attempt.Id]);
        await Assert.That(newDay[0].ConfirmedAtUtc).IsEqualTo(Midnight);
    }

    [Test]
    public async ValueTask SuccessOneTickBeforeMidnight_ShouldBelongToEndingDay(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);

        //Act
        await HandleAsync(attempt, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", TestClock.At(Midnight.AddTicks(-1)), cancellationToken);

        //Assert
        await Assert.That((await ExportAsync(Day, cancellationToken)).Select(row => row.PaymentId)).IsEquivalentTo([attempt.Id]);
        await Assert.That(await ExportAsync(Day.AddDays(1), cancellationToken)).IsEmpty();
    }

    [Test]
    public async ValueTask RepeatedAndLateEvents_ShouldKeepOneRowWithFirstConfirmationTime(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);
        DateTime confirmedAt = Midnight.AddHours(-3);
        string eventId = $"evt_{Guid.NewGuid():N}";
        await HandleAsync(attempt, PaymentWebhookEventTypes.Succeeded, eventId, TestClock.At(confirmedAt), cancellationToken);

        //Act: the same event again, a second success with a new id, and a failure after the success.
        ErrorOr<PaymentWebhookResponse> repeated = await HandleAsync(
            attempt, PaymentWebhookEventTypes.Succeeded, eventId, TestClock.At(confirmedAt.AddMinutes(1)), cancellationToken);
        ErrorOr<PaymentWebhookResponse> secondSuccess = await HandleAsync(
            attempt, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", TestClock.At(confirmedAt.AddHours(1)), cancellationToken);
        ErrorOr<PaymentWebhookResponse> lateFailure = await HandleAsync(
            attempt, PaymentWebhookEventTypes.Failed, $"evt_{Guid.NewGuid():N}", TestClock.At(confirmedAt.AddHours(2)), cancellationToken);

        //Assert
        await Assert.That(repeated.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Duplicate);
        await Assert.That(secondSuccess.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Ignored);
        await Assert.That(lateFailure.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Ignored);
        PaymentExportRow[] rows = await ExportAsync(Day, cancellationToken);
        await Assert.That(rows).Count().IsEqualTo(1);
        await Assert.That(rows[0]).IsEqualTo(new PaymentExportRow(
            attempt.Id, attempt.ProviderPaymentId!, attempt.BookingId, confirmedAt, 100.00m, "USD", 0.8m, 80.00m, IsLate: false
        ));
    }

    [Test]
    public async ValueTask DeclinedPayment_ShouldNotBeExported(CancellationToken cancellationToken)
    {
        //Arrange
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken);

        //Act
        await HandleAsync(attempt, PaymentWebhookEventTypes.Failed, $"evt_{Guid.NewGuid():N}", TestClock.At(Midnight.AddHours(-3)), cancellationToken);

        //Assert
        await Assert.That(await ExportAsync(Day, cancellationToken)).IsEmpty();
    }

    [Test]
    public async ValueTask PaymentsConfirmedAtSameTime_ShouldBeOrderedByPaymentIdText(CancellationToken cancellationToken)
    {
        //Arrange: as text, the way payment_id is written in the file, "1000…0002" comes before "2000…0001". Ordering by amount
        //would put the 20 EUR payment first, and SQL Server's own uniqueidentifier order (from the last bytes) would put "2000…0001"
        //first, so this order comes only from comparing the id as text.
        await thisApp.ResetAsync(cancellationToken);
        PaymentAttemptEntity firstAsText = await AddPendingPaymentAsync(
            cancellationToken, reset: false, id: Guid.Parse("10000000-0000-0000-0000-000000000002"), amountUsd: 100m);
        PaymentAttemptEntity lastAsText = await AddPendingPaymentAsync(
            cancellationToken, reset: false, id: Guid.Parse("20000000-0000-0000-0000-000000000001"), amountUsd: 25m);
        FakeTimeProvider clock = TestClock.At(Midnight.AddHours(-3));

        //Act
        await HandleAsync(lastAsText, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", clock, cancellationToken);
        await HandleAsync(firstAsText, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", clock, cancellationToken);

        //Assert
        PaymentExportRow[] rows = await ExportAsync(Day, cancellationToken);
        await Assert.That(rows.Select(row => row.PaymentId)).IsEquivalentTo([firstAsText.Id, lastAsText.Id], CollectionOrdering.Matching);
        await Assert.That(rows.Select(row => row.AmountEur)).IsEquivalentTo([(decimal?)80.00m, 20.00m], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(-1, false)]
    [Arguments(0, true)]
    [Arguments(60, true)]
    public async ValueTask Success_ShouldBeLate_WhenHoldHasEnded(int secondsAfterHoldEnd, bool expectedLate, CancellationToken cancellationToken)
    {
        //Arrange: the webhook treats a success at the very end of the hold as late (and asks support for a refund); so does the export.
        DateTime holdEnd = Midnight.AddHours(-3);
        PaymentAttemptEntity attempt = await AddPendingPaymentAsync(cancellationToken, holdExpiresAt: holdEnd);

        //Act
        await HandleAsync(
            attempt, PaymentWebhookEventTypes.Succeeded, $"evt_{Guid.NewGuid():N}", TestClock.At(holdEnd.AddSeconds(secondsAfterHoldEnd)), cancellationToken
        );

        //Assert: a late payment is still exported, because the money was received; the booking is confirmed only when it is not late.
        PaymentExportRow[] rows = await ExportAsync(Day, cancellationToken);
        await Assert.That(rows.Select(row => row.PaymentId)).IsEquivalentTo([attempt.Id]);
        await Assert.That(rows[0].IsLate).IsEqualTo(expectedLate);
        BookingEntity booking = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().SingleAsync(item => item.Id == attempt.BookingId, cancellationToken));
        await Assert.That(booking.PaymentState == BookingPaymentState.PaymentSucceded).IsEqualTo(!expectedLate);
    }

    /// <summary>
    /// A booking of a paid room with an attempt in USD (1 USD = 0.8 EUR; 100 USD = 80 EUR by default) the provider has accepted.
    /// The payment hold is active unless <paramref name="holdExpiresAt"/> says otherwise. Clears the database first unless
    /// <paramref name="reset"/> is false.
    /// </summary>
    private async ValueTask<PaymentAttemptEntity> AddPendingPaymentAsync(
        CancellationToken cancellationToken,
        bool reset = true,
        Guid? id = null,
        decimal amountUsd = 100m,
        DateTime? holdExpiresAt = null
    )
    {
        if(reset)
        {
            await thisApp.ResetAsync(cancellationToken);
        }
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(
                room.Id, user.Id, paymentState: BookingPaymentState.PendingPayment, pendingPaymentExpiresAt: holdExpiresAt ?? TestBookings.ActivePaymentExpiresAt
            ),
            cancellationToken
        );
        PaymentAttemptEntity attempt = new()
        {
            Id = id ?? Guid.CreateVersion7(),
            BookingId = booking.Id,
            Status = PaymentAttemptStatus.Pending,
            ProviderPaymentId = $"pay_{Guid.NewGuid():N}",
            CreatedAt = Midnight.AddDays(-1)
        };
        new CurrencyConversion(
            amountUsd, "USD", "EUR", 0.8m, TestExchangeRateProvider.RateDate, TestExchangeRateProvider.SourceName,
            CurrencyConversion.Calculate(amountUsd, 0.8m)
        ).ApplyTo(attempt);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.PaymentAttempts.AddAsync(attempt, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return attempt;
    }

    private async ValueTask<ErrorOr<PaymentWebhookResponse>> HandleAsync(
        PaymentAttemptEntity attempt,
        string type,
        string eventId,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        HandlePaymentWebhookCommand command = new(eventId, attempt.ProviderPaymentId!, type, clock.GetUtcNow());
        await using AppDbContext db = thisApp.CreateDbContext();
        HandlePaymentWebhookHandler handler = new(
            db,
            new BookingEmailFactory(clock),
            new SupportEmailFactory(clock),
            MsOptions.Create(new SupportEmailOptions { Address = "support@example.test" }),
            clock,
            NullLogger<HandlePaymentWebhookHandler>.Instance
        );
        return await handler.Handle(command, cancellationToken);
    }

    private async ValueTask<PaymentExportRow[]> ExportAsync(DateOnly date, CancellationToken cancellationToken)
    {
        await using AppDbContext db = thisApp.CreateDbContext();
        return [.. await new ExportPaymentsHandler(db).Handle(new ExportPaymentsQuery(date), cancellationToken)];
    }
}
