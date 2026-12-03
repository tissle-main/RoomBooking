using ErrorOr;
using Mediator;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;
using RoomBooking.WebAPI.Features.Payment.Services;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs the booking handlers in the test process with a <see cref="FakeTimeProvider"/>, so the payment hold can be
/// checked at its exact end. The database is the tests' SQL Server database; the Web API process is not involved.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class BookingHandlerClockTests(AppFixture thisApp)
{
    /// <summary>How long a booking of a paid room waits for payment (see README).</summary>
    private static readonly TimeSpan PaymentHold = TimeSpan.FromMinutes(15);
    private static DateTime HoldEnd { get; } = TestClock.Start.UtcDateTime.Add(PaymentHold);

    private sealed class AcceptingPaymentService : IPaymentService
    {
        public ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(Guid attemptId, decimal amount, string currency, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult<ErrorOr<PaymentInitiation>>(new PaymentInitiation($"pay_{attemptId:N}"));
        }
    }

    [Test]
    public async ValueTask CreateBooking_ShouldHoldPaidBookingForFifteenMinutesFromNow(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, RoomEntity room) = await AddUserAndPaidRoomAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.Create();

        //Act
        ErrorOr<BookingDto> result = await CreateBookingAsync(user, TestCommands.CreateBooking(room.Id), clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        BookingEntity stored = await thisApp.ExecuteDbContextAsync(async db => await db.Bookings.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(stored.PaymentState).IsEqualTo(BookingPaymentState.PendingPayment);
        await Assert.That(stored.PendingPaymentExpireAt).IsEqualTo(clock.UtcNow().Add(PaymentHold));
    }

    [Test]
    public async ValueTask CreateBooking_ShouldFail_WhileExistingHoldIsActive(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd.AddSeconds(-1));

        //Act
        ErrorOr<BookingDto> result = await CreateBookingAsync(user, TestCommands.CreateBooking(booking.RoomId), clock, cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(BookingErrors.BookingOverlapsErrorCode);
    }

    [Test]
    public async ValueTask CreateBooking_ShouldSucceed_WhenExistingHoldEndsNow(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd);

        //Act
        ErrorOr<BookingDto> result = await CreateBookingAsync(user, TestCommands.CreateBooking(booking.RoomId), clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
    }

    [Test]
    public async ValueTask CancelBooking_ShouldSucceed_WhileHoldIsActive(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd.AddSeconds(-1));

        //Act
        ErrorOr<Unit> result = await CancelBookingAsync(user, booking, clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
    }

    [Test]
    public async ValueTask CancelBooking_ShouldFail_WhenHoldEndsNow(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd);

        //Act
        ErrorOr<Unit> result = await CancelBookingAsync(user, booking, clock, cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(BookingErrors.BookingCannotBeCancelledErrorCode);
    }

    [Test]
    public async ValueTask PayForBooking_ShouldStartPaymentAtCurrentTime_WhileHoldIsActive(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd.AddSeconds(-1));

        //Act
        ErrorOr<PayForBookingResponse> result = await PayForBookingAsync(user, booking, clock, cancellationToken);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(attempt.CreatedAt).IsEqualTo(clock.UtcNow());
    }

    [Test]
    public async ValueTask PayForBooking_ShouldFail_WhenHoldEndsNow(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity user, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd);

        //Act
        ErrorOr<PayForBookingResponse> result = await PayForBookingAsync(user, booking, clock, cancellationToken);

        //Assert
        await Assert.That(result.FirstError.Code).IsEqualTo(BookingErrors.BookingCannotBePaidErrorCode);
    }

    [Test]
    public async ValueTask GetActiveBookings_ShouldShowPendingBooking_WhileHoldIsActive(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity owner, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd.AddSeconds(-1));

        //Act
        IBookingDto[] bookings = await GetActiveBookingsAsync(owner, booking, clock, cancellationToken);

        //Assert
        Guid[] ownBookingIds = bookings.OfType<BookingDto>().Select(item => item.Id).ToArray();
        await Assert.That(ownBookingIds).IsEquivalentTo([booking.Id]);
    }

    [Test]
    public async ValueTask GetActiveBookings_ShouldHidePendingBooking_WhenHoldEndsNow(CancellationToken cancellationToken)
    {
        //Arrange
        (UserEntity owner, BookingEntity booking) = await AddUserWithPendingBookingAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.At(HoldEnd);

        //Act
        IBookingDto[] bookings = await GetActiveBookingsAsync(owner, booking, clock, cancellationToken);

        //Assert
        await Assert.That(bookings).IsEmpty();
    }

    private async ValueTask<(UserEntity User, RoomEntity Room)> AddUserAndPaidRoomAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        return (user, room);
    }

    /// <summary>A booking of a paid room for the default period, waiting for payment until <see cref="HoldEnd"/>.</summary>
    private async ValueTask<(UserEntity User, BookingEntity Booking)> AddUserWithPendingBookingAsync(CancellationToken cancellationToken)
    {
        (UserEntity user, RoomEntity room) = await AddUserAndPaidRoomAsync(cancellationToken);
        BookingEntity booking = await thisApp.AddBookingAsync(
            TestBookings.Create(room.Id, user.Id, paymentState: BookingPaymentState.PendingPayment, pendingPaymentExpiresAt: HoldEnd),
            cancellationToken
        );
        return (user, booking);
    }

    private async ValueTask<ErrorOr<BookingDto>> CreateBookingAsync(
        UserEntity user,
        CreateBookingCommand command,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        command.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        return await new CreateBookingHandler(db, new BookingEmailFactory(clock), clock).Handle(command, cancellationToken);
    }

    private async ValueTask<ErrorOr<Unit>> CancelBookingAsync(UserEntity user, BookingEntity booking, TimeProvider clock, CancellationToken cancellationToken)
    {
        CancelBookingCommand command = new(booking.Id);
        command.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        return await new CancelBookingHandler(db, clock).Handle(command, cancellationToken);
    }

    private async ValueTask<ErrorOr<PayForBookingResponse>> PayForBookingAsync(
        UserEntity user,
        BookingEntity booking,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        PayForBookingCommand command = TestCommands.PayForBooking(booking.Id);
        command.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        return await new PayForBookingHandler(db, new AcceptingPaymentService(), new CurrencyConverter(new TestExchangeRateProvider(), clock), clock).Handle(command, cancellationToken);
    }

    private async ValueTask<IBookingDto[]> GetActiveBookingsAsync(
        UserEntity user,
        BookingEntity booking,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        GetActiveBookingsQuery query = new(booking.RoomId, DateOnly.FromDateTime(booking.StartTime.UtcDateTime));
        query.User = user;
        await using AppDbContext db = thisApp.CreateDbContext();
        ErrorOr<IEnumerable<IBookingDto>> result = await new GetActiveBookingsHandler(db, clock).Handle(query, cancellationToken);
        await Assert.That(result.IsError).IsFalse();
        return result.Value.ToArray();
    }
}
