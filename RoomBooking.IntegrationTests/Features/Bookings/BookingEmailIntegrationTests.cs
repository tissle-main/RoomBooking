using System.Net;
using System.Text.Json;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class BookingEmailIntegrationTests(AppFixture thisApp)
{
    private static DateTimeOffset StartTime { get; } = new(2030, 4, 5, 10, 30, 0, TimeSpan.Zero);
    private static DateTimeOffset EndTime { get; } = new(2030, 4, 5, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async ValueTask BookingEmail_ShouldBeSentRightAway_WhenRoomIsFree(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: true, cancellationToken);
        CreateBookingCommand command = CreateUniqueBooking(room.Id);

        //Act
        BookingDto booking = await CreateBookingAsync(command, cancellationToken);

        //Assert
        await Assert.That(await CountOutboxEmailsAsync(user, cancellationToken)).IsEqualTo(1);
        await AssertConfirmationEmailAsync(user, command, room, booking, cancellationToken);
    }

    [Test]
    public async ValueTask BookingEmail_ShouldBeSentOnlyAfterPaymentSucceeds_WhenRoomIsPaid(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        CreateBookingCommand command = CreateUniqueBooking(room.Id);
        BookingDto booking = await CreateBookingAsync(command, cancellationToken);
        await Assert.That(await CountOutboxEmailsAsync(user, cancellationToken)).IsEqualTo(0);

        PayForBookingResponse payment = await StartPaymentAsync(booking, cancellationToken);
        await Assert.That(await CountOutboxEmailsAsync(user, cancellationToken)).IsEqualTo(0);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await AssertConfirmationEmailAsync(user, command, room, booking, cancellationToken);
    }

    [Test]
    public async ValueTask BookingEmail_ShouldNotBeQueued_WhenPaymentFails(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        Guid roomId = (await thisApp.AddRoomAsync(isFree: false, cancellationToken)).Id;
        BookingDto booking = await CreateBookingAsync(TestCommands.CreateBooking(roomId, StartTime, EndTime), cancellationToken);
        PayForBookingResponse payment = await StartPaymentAsync(booking, cancellationToken);

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("fail", payment.ProviderPaymentId, cancellationToken);

        //Assert
        await Assert.That(delivery.WebhookStatusCode).IsEqualTo((int)HttpStatusCode.OK);
        await Assert.That(await CountOutboxEmailsAsync(user, cancellationToken)).IsEqualTo(0);
        BookingPaymentState state = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.Where(item => item.Id == booking.Id).Select(item => item.PaymentState).SingleAsync(cancellationToken));
        await Assert.That(state).IsEqualTo(BookingPaymentState.PaymentFailed);
    }

    [Test]
    public async ValueTask EmailOutbox_ShouldRemainPending_WhenDeliveryFails(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        Guid emailId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            EmailOutboxEntity email = new()
            {
                Recipient = "not-an-email-address",
                Subject = $"Invalid recipient {Guid.NewGuid():N}",
                Body = "This message must fail validation before delivery.",
                CreatedAt = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow
            };
            await db.EmailOutbox.AddAsync(email, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return email.Id;
        });

        //Act
        EmailOutboxEntity? failedEmail = await WaitForFailedDeliveryAsync(emailId, cancellationToken);

        //Assert
        await Assert.That(failedEmail).IsNotNull();
        await Assert.That(failedEmail!.Attempts).IsGreaterThan(0);
        await Assert.That(failedEmail.SentAt).IsNull();
        await Assert.That(failedEmail.LastError).Contains("Email.DeliveryFailed");
        await Assert.That(failedEmail.NextAttemptAt).IsGreaterThan(DateTime.UtcNow);
    }

    /// <summary>A title no other message in Mailpit has, so the test finds its own email.</summary>
    [Test]
    public async ValueTask BookingEmail_ShouldBeSent_WhenTitleHasLineBreaks(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: true, cancellationToken);
        string marker = Guid.NewGuid().ToString("N");
        CreateBookingCommand command = TestCommands.CreateBooking(room.Id, StartTime, EndTime, title: $"Email test\r\n{marker}");

        //Act
        await CreateBookingAsync(command, cancellationToken);

        //Assert
        string expectedSubject = $"Бронювання підтверджено - Email test {marker}";
        JsonElement message = await thisApp.WaitForEmailAsync(user.Email!, expectedSubject, cancellationToken);
        await Assert.That(message.GetProperty("Subject").GetString()).IsEqualTo(expectedSubject);
        await thisApp.WaitForOutboxDeliveredAsync(cancellationToken);
        EmailOutboxEntity email = await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Recipient == user.Email, cancellationToken));
        await Assert.That(email.SentAt).IsNotNull();
        await Assert.That(email.Attempts).IsEqualTo(0);
        await Assert.That(email.LastError).IsNull();
    }

    private static CreateBookingCommand CreateUniqueBooking(Guid roomId)
    {
        return TestCommands.CreateBooking(roomId, StartTime, EndTime, title: $"Email test {Guid.NewGuid():N}");
    }

    private async ValueTask<BookingDto> CreateBookingAsync(CreateBookingCommand command, CancellationToken cancellationToken)
    {
        (HttpResponseMessage message, BookingDto? booking) = await thisApp.HttpClient.SendCreateBookingAndReadAsync(command, cancellationToken);
        using(message)
        {
            await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
        await Assert.That(booking).IsNotNull();
        return booking!;
    }

    private async ValueTask<PayForBookingResponse> StartPaymentAsync(BookingDto booking, CancellationToken cancellationToken)
    {
        using HttpResponseMessage message = await thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
        return (await message.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
    }

    private async ValueTask<int> CountOutboxEmailsAsync(UserEntity user, CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.CountAsync(item => item.Recipient == user.Email, cancellationToken));
    }

    private async ValueTask AssertConfirmationEmailAsync(
        UserEntity user,
        CreateBookingCommand command,
        RoomEntity room,
        BookingDto booking,
        CancellationToken cancellationToken
    )
    {
        string expectedSubject = $"Бронювання підтверджено - {command.Title}";
        JsonElement message = await thisApp.WaitForEmailAsync(user.Email!, expectedSubject, cancellationToken);
        string body = await thisApp.GetEmailTextAsync(message, cancellationToken);
        await Assert.That(message.GetProperty("Subject").GetString()).IsEqualTo(expectedSubject);
        await Assert.That(body).Contains(room.Name);
        await Assert.That(body).Contains(StartTime.UtcDateTime.ToString("O"));
        await Assert.That(body).Contains(EndTime.UtcDateTime.ToString("O"));
        await Assert.That(body).Contains(booking.Id.ToString());
    }

    private async ValueTask<EmailOutboxEntity?> WaitForFailedDeliveryAsync(Guid emailId, CancellationToken cancellationToken)
    {
        DateTime timeoutAt = DateTime.UtcNow.AddSeconds(15);
        do
        {
            EmailOutboxEntity? email = await thisApp.ExecuteDbContextAsync(async db =>
                await db.EmailOutbox.AsNoTracking().SingleOrDefaultAsync(item => item.Id == emailId, cancellationToken));
            if(email?.Attempts > 0)
            {
                return email;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
        while(DateTime.UtcNow < timeoutAt);

        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.AsNoTracking().SingleOrDefaultAsync(item => item.Id == emailId, cancellationToken));
    }
}
