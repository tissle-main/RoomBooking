using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Payment;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs the pay handler in the test process with a fake payment provider, for provider answers the simulator does not give.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayForBookingProviderTests(AppFixture thisApp)
{
    private const string ProviderErrorCode = "Payment.ProviderUnavailable";

    private sealed class FakePaymentService(bool accepts) : IPaymentService
    {
        public ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(Guid attemptId, decimal amount, string currency, CancellationToken cancellationToken)
        {
            ErrorOr<PaymentInitiation> result = accepts
                ? new PaymentInitiation($"pay_{attemptId:N}")
                : Error.Failure(ProviderErrorCode, "The payment provider is unavailable.");
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Answers with a timeout first, then like a provider with idempotency keys: one payment per key.</summary>
    private sealed class TimingOutPaymentService(int timeouts, TimeSpan delay = default) : IPaymentService
    {
        private int thisCalls;

        public System.Collections.Concurrent.ConcurrentQueue<Guid> AttemptIds { get; } = new();

        public async ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(Guid attemptId, decimal amount, string currency, CancellationToken cancellationToken)
        {
            AttemptIds.Enqueue(attemptId);
            if(delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }
            return Interlocked.Increment(ref thisCalls) <= timeouts
                ? PaymentErrors.PaymentProviderTimeout()
                : new PaymentInitiation($"pay_{attemptId:N}");
        }
    }

    [Test]
    public async ValueTask Handler_ShouldKeepAttemptPending_WhenProviderTimesOut(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, new TimingOutPaymentService(timeouts: 1), TestClock.Create(), cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(PaymentErrors.PaymentProviderTimeoutErrorCode);
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(attempt.Status).IsEqualTo(PaymentAttemptStatus.Pending);
        await Assert.That(attempt.ProviderPaymentId).IsNull();
        BookingPaymentState state = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.Where(item => item.Id == booking.Id).Select(item => item.PaymentState).SingleAsync(cancellationToken));
        await Assert.That(state).IsEqualTo(BookingPaymentState.PendingPayment);
    }

    [Test]
    public async ValueTask Handler_ShouldResumeSameAttempt_AfterProviderTimedOut(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        TimingOutPaymentService provider = new(timeouts: 1);
        FakeTimeProvider clock = TestClock.Create();
        await PayAsync(user, booking, provider, clock, cancellationToken);

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, provider, clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(result.Value.AttemptId).IsEqualTo(attempt.Id);
        await Assert.That(attempt.Status).IsEqualTo(PaymentAttemptStatus.Pending);
        await Assert.That(attempt.ProviderPaymentId).IsEqualTo($"pay_{attempt.Id:N}");
        await Assert.That(provider.AttemptIds).IsEquivalentTo([attempt.Id, attempt.Id]);
    }

    [Test]
    public async ValueTask Handler_ShouldCreateOneAttempt_ForParallelRequests(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        TimingOutPaymentService provider = new(timeouts: 0, delay: TimeSpan.FromMilliseconds(200));
        FakeTimeProvider clock = TestClock.Create();

        //Act
        ErrorOr<PayForBookingResponse>[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => PayAsync(user, booking, provider, clock, cancellationToken).AsTask())
        );

        //Assert
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(attempt.ProviderPaymentId).IsEqualTo($"pay_{attempt.Id:N}");
        await Assert.That(provider.AttemptIds.Distinct()).IsEquivalentTo([attempt.Id]);
        foreach(ErrorOr<PayForBookingResponse> result in results)
        {
            if(result.IsError)
            {
                await Assert.That(result.FirstError.Code).IsEqualTo(PaymentErrors.PaymentInProgressErrorCode);
            }
            else
            {
                await Assert.That(result.Value.AttemptId).IsEqualTo(attempt.Id);
            }
        }
    }

    [Test]
    public async ValueTask Handler_ShouldMarkAttemptAndBookingFailed_WhenProviderRejectsPayment(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.Create();

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, new FakePaymentService(accepts: false), clock, cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(ProviderErrorCode);
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(attempt.Status).IsEqualTo(PaymentAttemptStatus.Failed);
        await Assert.That(attempt.CompletedAt).IsEqualTo(clock.UtcNow());
        await Assert.That(attempt.FailureReason).IsEqualTo("The payment provider is unavailable.");
        await Assert.That(attempt.ProviderPaymentId).IsNull();
        BookingPaymentState state = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.Where(item => item.Id == booking.Id).Select(item => item.PaymentState).SingleAsync(cancellationToken));
        await Assert.That(state).IsEqualTo(BookingPaymentState.PaymentFailed);
    }

    [Test]
    public async ValueTask Handler_ShouldAllowNewAttempt_AfterProviderRejectedPayment(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.Create();
        await PayAsync(user, booking, new FakePaymentService(accepts: false), clock, cancellationToken);

        //Act
        ErrorOr<PayForBookingResponse> result = await PayAsync(user, booking, new FakePaymentService(accepts: true), clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        PaymentAttemptStatus[] statuses = await thisApp.ExecuteDbContextAsync(async db =>
            await db.PaymentAttempts.OrderBy(item => item.CreatedAt).ThenBy(item => item.Status).Select(item => item.Status).ToArrayAsync(cancellationToken));
        await Assert.That(statuses).IsEquivalentTo([PaymentAttemptStatus.Failed, PaymentAttemptStatus.Pending]);
        BookingPaymentState state = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.Where(item => item.Id == booking.Id).Select(item => item.PaymentState).SingleAsync(cancellationToken));
        await Assert.That(state).IsEqualTo(BookingPaymentState.PendingPayment);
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

    private async ValueTask<ErrorOr<PayForBookingResponse>> PayAsync(
        UserEntity user,
        BookingEntity booking,
        IPaymentService paymentService,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        PayForBookingCommand command = TestCommands.PayForBooking(booking.Id);
        command.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        return await new PayForBookingHandler(db, paymentService, new CurrencyConverter(new TestExchangeRateProvider(), clock), clock).Handle(command, cancellationToken);
    }
}
