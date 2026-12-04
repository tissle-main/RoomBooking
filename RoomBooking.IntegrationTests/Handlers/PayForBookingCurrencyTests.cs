using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Email.Options;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.ExchangeRates;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Payment.Webhook;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs the pay handler in the test process with a controllable rate provider: the amount in the accounting currency (EUR) is
/// fixed when the attempt is created, a payment in EUR asks for no rate, and without a rate nothing is sent to the payment provider.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayForBookingCurrencyTests(AppFixture thisApp)
{
    /// <summary>Accepts every payment and remembers what it was asked to charge.</summary>
    private sealed class RecordingPaymentService : IPaymentService
    {
        public List<(decimal Amount, string Currency)> Charges { get; } = [];

        public ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(Guid attemptId, decimal amount, string currency, CancellationToken cancellationToken)
        {
            Charges.Add((amount, currency));
            return ValueTask.FromResult<ErrorOr<PaymentInitiation>>(new PaymentInitiation($"pay_{attemptId:N}"));
        }
    }

    [Test]
    public async ValueTask Handler_ShouldStoreConversion_AndChargeOriginalCurrency(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        RecordingPaymentService payments = new();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, 100m, "USD", payments, new TestExchangeRateProvider(), cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        PaymentAttemptEntity attempt = await GetAttemptAsync(cancellationToken);
        await Assert.That(attempt.Amount).IsEqualTo(100m);
        await Assert.That(attempt.Currency).IsEqualTo("USD");
        await Assert.That(attempt.AmountTarget).IsEqualTo(80.00m);
        await Assert.That(attempt.ExchangeRate).IsEqualTo(0.8m);
        await Assert.That(attempt.ExchangeRateDate).IsEqualTo(TestExchangeRateProvider.RateDate);
        await Assert.That(attempt.ExchangeRateSource).IsEqualTo(TestExchangeRateProvider.SourceName);
        await Assert.That(CurrencyConversion.Recalculate(attempt)).IsEqualTo(80.00m);
        //EUR is only for accounting: the customer is charged in the original currency.
        await Assert.That(payments.Charges).IsEquivalentTo([(100m, "USD")]);
    }

    [Test]
    public async ValueTask Handler_ShouldNotAskForRate_WhenPaymentIsInEur(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        TestExchangeRateProvider rates = new();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, 100m, "EUR", new RecordingPaymentService(), rates, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(rates.Calls).IsEqualTo(0);
        PaymentAttemptEntity attempt = await GetAttemptAsync(cancellationToken);
        await Assert.That(attempt.AmountTarget).IsEqualTo(100.00m);
        await Assert.That(attempt.ExchangeRate).IsEqualTo(1m);
        await Assert.That(attempt.Currency).IsEqualTo("EUR");
        await Assert.That(attempt.ExchangeRateSource).IsEqualTo(CurrencyConversion.IdentitySource);
    }

    [Test]
    public async ValueTask Handler_ShouldNotStartPayment_WhenRateIsUnavailable(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        RecordingPaymentService payments = new();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(
            user, booking, 100m, "USD", payments, new TestExchangeRateProvider { IsUnavailable = true }, cancellationToken
        );

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.ProviderUnavailableErrorCode);
        await Assert.That(payments.Charges).IsEmpty();
        int attempts = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attempts).IsEqualTo(0);
        BookingPaymentState state = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.Where(item => item.Id == booking.Id).Select(item => item.PaymentState).SingleAsync(cancellationToken));
        await Assert.That(state).IsEqualTo(BookingPaymentState.PendingPayment);
    }

    /// <summary>
    /// 1 EUR = 0.5 XXX, so 1 XXX = 2 EUR: the largest storable price converts to more EUR than the database stores. The payment is
    /// refused before anything is saved or sent to the provider.
    /// </summary>
    [Test]
    public async ValueTask Handler_ShouldNotStartPayment_WhenAmountInEurIsTooLargeToStore(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        RecordingPaymentService payments = new();
        TestExchangeRateProvider rates = new();
        rates.Rates["XXX"] = 0.5m;

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(
            user, booking, PaymentAccounting.MaxStoredAmount, "XXX", payments, rates, cancellationToken
        );

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(PaymentErrors.PaymentAmountOutOfRangeErrorCode);
        await Assert.That(result.FirstError.Type).IsEqualTo(ErrorType.Validation);
        await Assert.That(payments.Charges).IsEmpty();
        int attempts = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attempts).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Handler_ShouldNotStartPayment_WhenCurrencyIsUnsupported(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        RecordingPaymentService payments = new();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, 100m, "XYZ", payments, new TestExchangeRateProvider(), cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ExchangeRateErrors.UnsupportedCurrencyErrorCode);
        await Assert.That(payments.Charges).IsEmpty();
        int attempts = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attempts).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Webhook_ShouldKeepFixedAmount_WhenRateChangesAfterPaymentStarted(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        TestExchangeRateProvider rates = new();
        ErrorOr<PayForBookingResponse> payment = await PayAsync(user, booking, 100m, "USD", new RecordingPaymentService(), rates, cancellationToken);
        rates.Rates["USD"] = 1.10m;

        //Act
        ErrorOr<PaymentWebhookResponse> result = await HandleSuccessAsync(payment.Value.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(result.Value.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        PaymentAttemptEntity attempt = await GetAttemptAsync(cancellationToken);
        await Assert.That(attempt.Status).IsEqualTo(PaymentAttemptStatus.Succeeded);
        await Assert.That(attempt.AmountTarget).IsEqualTo(80.00m);
        await Assert.That(attempt.ExchangeRate).IsEqualTo(0.8m);
        await Assert.That(CurrencyConversion.Recalculate(attempt)).IsEqualTo(80.00m);
    }

    [Test]
    public async ValueTask Handler_ShouldKeepFixedAmount_WhenResumingAttemptAfterTimeout(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        TestExchangeRateProvider rates = new();
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            //An attempt whose provider call timed out: pending, without a provider payment id.
            PaymentAttemptEntity pending = new() { BookingId = booking.Id, Status = PaymentAttemptStatus.Pending, CreatedAt = TestClock.Start.UtcDateTime };
            (await new CurrencyConverter(rates, TestClock.Create()).ConvertAsync(100m, "USD", "EUR", cancellationToken)).Value.ApplyTo(pending);
            await db.PaymentAttempts.AddAsync(pending, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        rates.Rates["USD"] = 1.10m;
        RecordingPaymentService payments = new();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, 100m, "USD", payments, rates, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(rates.Calls).IsEqualTo(1);
        PaymentAttemptEntity attempt = await GetAttemptAsync(cancellationToken);
        await Assert.That(attempt.AmountTarget).IsEqualTo(80.00m);
        await Assert.That(attempt.ExchangeRate).IsEqualTo(0.8m);
        await Assert.That(payments.Charges).IsEquivalentTo([(100m, "USD")]);
    }

    private async ValueTask<(UserEntity User, BookingEntity Booking)> AddUserWithPendingBookingAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, user.Id, paymentState: BookingPaymentState.PendingPayment, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );
        return (user, booking);
    }

    private async ValueTask<PaymentAttemptEntity> GetAttemptAsync(CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
    }

    private async ValueTask<ErrorOr<PayForBookingResponse>> PayAsync(
        UserEntity user,
        BookingEntity booking,
        decimal price,
        string currency,
        IPaymentService paymentService,
        IExchangeRateProvider rateProvider,
        CancellationToken cancellationToken
    )
    {
        TimeProvider clock = TestClock.Create();
        PayForBookingCommand command = TestCommands.PayForBooking(booking.Id) with { Price = price, Currency = currency };
        command.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        return await new PayForBookingHandler(db, paymentService, new CurrencyConverter(rateProvider, clock), clock).Handle(command, cancellationToken);
    }

    private async ValueTask<ErrorOr<PaymentWebhookResponse>> HandleSuccessAsync(string providerPaymentId, CancellationToken cancellationToken)
    {
        TimeProvider clock = TestClock.Create();
        HandlePaymentWebhookCommand command = new($"evt_{Guid.NewGuid():N}", providerPaymentId, PaymentWebhookEventTypes.Succeeded, clock.GetUtcNow());
        await using AppDbContext db = thisApp.CreateDbContext();
        HandlePaymentWebhookHandler handler = new(
            db,
            new BookingEmailFactory(clock),
            new SupportEmailFactory(clock),
            MsOptions.Create(new SupportEmailOptions()),
            clock,
            NullLogger<HandlePaymentWebhookHandler>.Instance
        );
        return await handler.Handle(command, cancellationToken);
    }
}
