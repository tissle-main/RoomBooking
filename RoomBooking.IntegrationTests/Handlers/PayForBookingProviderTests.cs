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
        return await new PayForBookingHandler(db, paymentService, clock).Handle(command, cancellationToken);
    }
}
