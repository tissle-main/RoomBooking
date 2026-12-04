using RoomBooking.Testing;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using Microsoft.AspNetCore.Http;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class PayForBookingHandlerTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Handler_ShouldStartPayment_AndLeaveBookingPending(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        PayForBookingResponse? response = await message.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        await Assert.That(response).IsNotNull();
        await Assert.That(response!.ProviderPaymentId).IsNotNullOrWhiteSpace();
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
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenPaymentIsAlreadyInProgress(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);
        using HttpResponseMessage firstMessage = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        await firstMessage.ShouldHaveStatusAsync(HttpStatusCode.Accepted);

        //Act
        using HttpResponseMessage repeatedMessage = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await repeatedMessage.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
        int attemptCount = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attemptCount).IsEqualTo(1);
    }

    /// <summary>A double click: the same pay request sent twice at once through the API and the payment simulator.</summary>
    [Test]
    public async ValueTask Handler_ShouldCreateOneAttempt_WhenRequestsArriveTogether(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        HttpResponseMessage[] messages = await Task.WhenAll(
            thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken).AsTask(),
            thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken).AsTask()
        );

        //Assert
        try
        {
            HttpStatusCode[] statuses = messages.Select(m => m.StatusCode).ToArray();
            await Assert.That(statuses).Contains(HttpStatusCode.Accepted);
            await Assert.That(statuses.All(s => s is HttpStatusCode.Accepted or HttpStatusCode.Conflict)).IsTrue();
            PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db =>
                await db.PaymentAttempts.AsNoTracking().SingleAsync(a => a.BookingId == command.BookingId, cancellationToken));
            await Assert.That(attempt.ProviderPaymentId).IsNotNull();
            foreach(HttpResponseMessage message in messages.Where(m => m.StatusCode == HttpStatusCode.Accepted))
            {
                PayForBookingResponse? response = await message.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken);
                await Assert.That(response!.AttemptId).IsEqualTo(attempt.Id);
                await Assert.That(response.ProviderPaymentId).IsEqualTo(attempt.ProviderPaymentId);
            }
        }
        finally
        {
            foreach(HttpResponseMessage message in messages)
            {
                message.Dispose();
            }
        }
    }

    [Test]
    public async ValueTask Handler_ShouldAllowNewAttempt_AfterFailedAttempt(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);
        using HttpResponseMessage firstMessage = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        PayForBookingResponse first = (await firstMessage.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await thisApp.SimulateAsync("fail", first.ProviderPaymentId, cancellationToken);

        //Act
        using HttpResponseMessage secondMessage = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await secondMessage.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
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
    [Arguments(BookingPaymentState.NotRequired)]
    [Arguments(BookingPaymentState.PaymentSucceded)]
    [Arguments(BookingPaymentState.PendingPayment)]
    public async ValueTask Handler_ShouldFail_WhenPeriodWasTakenAfterFailedAttempt(BookingPaymentState otherState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity failedBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, users[0].User.Id, paymentState: BookingPaymentState.PaymentFailed, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );
        await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, users[1].User.Id, paymentState: otherState, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(failedBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            BookingEntity booking = await db.Bookings.SingleAsync(b => b.Id == failedBooking.Id, cancellationToken);
            await Assert.That(booking.PaymentState).IsEqualTo(BookingPaymentState.PaymentFailed);
            int attempts = await db.PaymentAttempts.CountAsync(cancellationToken);
            await Assert.That(attempts).IsEqualTo(0);
        });
    }

    [Test]
    [Arguments(BookingPaymentState.PaymentFailed)]
    [Arguments(BookingPaymentState.PendingPayment)]
    public async ValueTask Handler_ShouldAllowRetry_WhenOtherBookingNoLongerHoldsPeriod(BookingPaymentState otherState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity failedBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, users[0].User.Id, paymentState: BookingPaymentState.PaymentFailed, pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt),
            cancellationToken
        );
        //A failed payment and an expired hold do not hold the period.
        DateTime otherExpiresAt = otherState == BookingPaymentState.PendingPayment ? TestBookings.ExpiredPaymentAt : TestBookings.ActivePaymentExpiresAt;
        await thisApp.AddBookingAsync(
            TestBookings.Create(roomId, users[1].User.Id, paymentState: otherState, pendingPaymentExpiresAt: otherExpiresAt),
            cancellationToken
        );
        await thisApp.AuthenticateAsAsync(users[0].User, users[0].Password, cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(failedBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
    }

    [Test]
    [Arguments(BookingPaymentState.PendingPayment)]
    [Arguments(BookingPaymentState.PaymentFailed)]
    public async ValueTask Handler_ShouldFail_WhenPaymentExpirationHasPassed(BookingPaymentState paymentState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken, paymentState, TestBookings.ExpiredPaymentAt);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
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
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking();

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingNotFound(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking();

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingBelongsToAnotherUser(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity User, string Password)[] users = await thisApp.AddUsersAsync(2, cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity seededBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(
                roomId,
                users[0].User.Id,
                paymentState: BookingPaymentState.PendingPayment
            ),
            cancellationToken
        );
        await thisApp.AuthenticateAsAsync(users[1].User, users[1].Password, cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
    }

    [Test]
    [Arguments(BookingPaymentState.NotRequired)]
    [Arguments(BookingPaymentState.PaymentSucceded)]
    public async ValueTask Handler_ShouldFail_WhenBookingCannotBePaid(BookingPaymentState paymentState, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity seededBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(
                roomId,
                user.Id,
                paymentState: paymentState
            ),
            cancellationToken
        );
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenBookingIsCancelled(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingEntity seededBooking = await thisApp.AddBookingAsync(
            TestBookings.Create(
                roomId,
                user.Id,
                paymentState: BookingPaymentState.PendingPayment,
                cancelled: true
            ),
            cancellationToken
        );
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id);

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenPriceIsNegative(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking() with { Price = -1m };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.UnprocessableEntity);
    }

    /// <summary>
    /// A price with more decimals than are stored, or of zero, is rejected before the rate is asked and the provider is called:
    /// no attempt is saved, so the provider has no payment and the booking keeps its state.
    /// </summary>
    [Test]
    [Arguments("100.005")]
    [Arguments("0")]
    public async ValueTask Handler_ShouldRejectPriceBeforeStartingPayment_WhenPriceIsNotStorable(string price, CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id) with
        {
            Price = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture),
            Currency = "USD"
        };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        HttpValidationProblemDetails? problem = await message.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.UnprocessableEntity);
        await Assert.That(problem!.Errors.Keys).IsEquivalentTo(["price"]);
        int attemptCount = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attemptCount).IsEqualTo(0);
    }

    /// <summary>The API runs with the fixed test rate 1 EUR = 1.25 USD, so 1 USD = 0.8 EUR (see the AppHost appsettings.Testing.json).</summary>
    [Test]
    public async ValueTask Handler_ShouldFixAmountInAccountingCurrency_AtTestRate(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id) with { Price = 100m, Currency = "USD" };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        PaymentAttemptEntity attempt = await thisApp.ExecuteDbContextAsync(async db =>
            await db.PaymentAttempts.AsNoTracking().SingleAsync(a => a.BookingId == command.BookingId, cancellationToken));
        await Assert.That(attempt.Amount).IsEqualTo(100m);
        await Assert.That(attempt.Currency).IsEqualTo("USD");
        await Assert.That(attempt.AmountTarget).IsEqualTo(80.00m);
        await Assert.That(attempt.ExchangeRate).IsEqualTo(0.8m);
        await Assert.That(attempt.ExchangeRateSource).IsEqualTo("Fixed");
        await Assert.That(attempt.ExchangeRateDate).IsEqualTo(new DateOnly(2026, 12, 1));
    }

    [Test]
    public async ValueTask Handler_ShouldReportCurrency_WhenItHasNoExchangeRate(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity seededBooking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        PayForBookingCommand command = TestCommands.PayForBooking(seededBooking.Id) with { Currency = "CHF" };

        //Act
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(command, cancellationToken);
        HttpValidationProblemDetails? problem = await message.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(cancellationToken);

        //Assert
        await message.ShouldHaveStatusAsync(HttpStatusCode.UnprocessableEntity);
        await Assert.That(problem!.Errors.Keys).IsEquivalentTo(["currency"]);
        int attemptCount = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attemptCount).IsEqualTo(0);
    }
}
