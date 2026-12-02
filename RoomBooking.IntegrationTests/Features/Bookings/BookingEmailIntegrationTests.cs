using System.Text.Json;
using Bogus;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Features.Auth;
using RoomBooking.IntegrationTests.Features.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Email;
using RoomBooking.WebAPI.Features.Payment.Webhook;

namespace RoomBooking.IntegrationTests.Features.Bookings;

[DependsOn<RoomSeedingTests>]
[DependsOn<LoginUserHandlerTests>]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class BookingEmailIntegrationTests(AppFixture thisApp)
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async ValueTask BookingEmail_ShouldContainBookingDetails(bool paymentRequired, CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken, min: 1, max: 1);
        (Guid roomId, string roomName) = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.OrderBy(item => item.Name).FirstAsync(cancellationToken);
            room.IsFree = !paymentRequired;
            await db.SaveChangesAsync(cancellationToken);
            return (room.Id, room.Name);
        });

        DateTimeOffset startTime = new(2030, 4, 5, 10, 30, 0, TimeSpan.Zero);
        DateTimeOffset endTime = new(2030, 4, 5, 12, 0, 0, TimeSpan.Zero);
        BookingEntity booking = new Faker<BookingEntity>().Valid(roomId).WithBookingPeriod(startTime, endTime).Generate();
        booking.Title = $"Email test {Guid.NewGuid():N}";
        CreateBookingCommand createCommand = new(booking);

        (HttpResponseMessage createResponse, BookingDto? bookingDto) = await thisApp.HttpClient.SendCreateBooking2(createCommand, cancellationToken);
        using(createResponse)
        {
            await Assert.That(createResponse.IsSuccessStatusCode).IsTrue();
            await Assert.That(bookingDto).IsNotNull();
        }

        if(paymentRequired)
        {
            int outboxCountBeforePayment = await thisApp.ExecuteDbContextAsync(async db =>
                await db.EmailOutbox.CountAsync(item => item.Recipient == user.Email, cancellationToken));
            await Assert.That(outboxCountBeforePayment).IsEqualTo(0);

            PayForBookingCommand payCommand = new Faker<PayForBookingCommand>().Valid().WithBookingId(bookingDto!.Id).Generate();
            using HttpResponseMessage paymentResponse = await thisApp.HttpClient.SendPayForBooking(payCommand, cancellationToken);
            await Assert.That(paymentResponse.StatusCode).IsEqualTo(System.Net.HttpStatusCode.Accepted);
            PayForBookingResponse payment = (await paymentResponse.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;

            int outboxCountBeforeWebhook = await thisApp.ExecuteDbContextAsync(async db =>
                await db.EmailOutbox.CountAsync(item => item.Recipient == user.Email, cancellationToken));
            await Assert.That(outboxCountBeforeWebhook).IsEqualTo(0);

            SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", payment.ProviderPaymentId, cancellationToken);
            await Assert.That(delivery.WebhookStatusCode).IsEqualTo(200);
        }
        else
        {
            int outboxCountAfterBooking = await thisApp.ExecuteDbContextAsync(async db =>
                await db.EmailOutbox.CountAsync(item => item.Recipient == user.Email, cancellationToken));
            await Assert.That(outboxCountAfterBooking).IsEqualTo(1);
        }

        string expectedSubject = $"Booking confirmed - {createCommand.Title}";
        JsonElement message = await WaitForEmailAsync(user.Email!, expectedSubject, cancellationToken);
        string messageId = message.GetProperty("ID").GetString()!;
        using HttpResponseMessage contentResponse = await thisApp.MailpitHttpClient.GetAsync($"/api/v1/message/{messageId}", cancellationToken);
        contentResponse.EnsureSuccessStatusCode();
        using JsonDocument content = await JsonDocument.ParseAsync(await contentResponse.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);

        string body = content.RootElement.GetProperty("Text").GetString()!;
        await Assert.That(message.GetProperty("Subject").GetString()).IsEqualTo(expectedSubject);
        await Assert.That(body).Contains(roomName);
        await Assert.That(body).Contains(startTime.UtcDateTime.ToString("O"));
        await Assert.That(body).Contains(endTime.UtcDateTime.ToString("O"));
        await Assert.That(body).Contains(bookingDto!.Id.ToString());
    }

    [Test]
    public async ValueTask BookingEmail_ShouldNotBeQueued_WhenPaymentFails(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUsers2AndLoginRandomAsync(cancellationToken, min: 1, max: 1);
        Guid roomId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RoomEntity room = await db.Rooms.OrderBy(item => item.Name).FirstAsync(cancellationToken);
            room.IsFree = false;
            await db.SaveChangesAsync(cancellationToken);
            return room.Id;
        });

        BookingEntity booking = new Faker<BookingEntity>().Valid(roomId)
            .WithBookingPeriod(new DateTimeOffset(2030, 4, 5, 10, 30, 0, TimeSpan.Zero), new DateTimeOffset(2030, 4, 5, 12, 0, 0, TimeSpan.Zero))
            .Generate();
        CreateBookingCommand createCommand = new(booking);
        (HttpResponseMessage createResponse, BookingDto? bookingDto) = await thisApp.HttpClient.SendCreateBooking2(createCommand, cancellationToken);
        using(createResponse)
        {
            await Assert.That(createResponse.IsSuccessStatusCode).IsTrue();
            await Assert.That(bookingDto).IsNotNull();
        }

        PayForBookingCommand payCommand = new(bookingDto!.Id, 50m, "UAH");
        using HttpResponseMessage paymentResponse = await thisApp.HttpClient.SendPayForBooking(payCommand, cancellationToken);
        await Assert.That(paymentResponse.StatusCode).IsEqualTo(System.Net.HttpStatusCode.Accepted);
        PayForBookingResponse payment = (await paymentResponse.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;

        SimulatorDelivery delivery = await thisApp.SimulateAsync("fail", payment.ProviderPaymentId, cancellationToken);

        await Assert.That(delivery.WebhookStatusCode).IsEqualTo(200);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            int outboxCount = await db.EmailOutbox.CountAsync(item => item.Recipient == user.Email, cancellationToken);
            await Assert.That(outboxCount).IsEqualTo(0);
            BookingEntity? savedBooking = await db.Bookings.SingleOrDefaultAsync(item => item.Id == bookingDto.Id, cancellationToken);
            await Assert.That(savedBooking?.PaymentState).IsEqualTo(BookingPaymentState.PaymentFailed);
        });
    }

    [Test]
    public async ValueTask EmailOutbox_ShouldRemainPending_WhenDeliveryFails(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        string subject = $"Invalid recipient {Guid.NewGuid():N}";
        Guid emailId = await thisApp.ExecuteDbContextAsync(async db =>
        {
            EmailOutboxEntity email = new()
            {
                Recipient = "not-an-email-address",
                Subject = subject,
                Body = "This message must fail validation before delivery.",
                CreatedAt = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow
            };
            await db.EmailOutbox.AddAsync(email, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return email.Id;
        });

        EmailOutboxEntity? failedEmail = await WaitForFailedDeliveryAsync(emailId, cancellationToken);

        await Assert.That(failedEmail).IsNotNull();
        await Assert.That(failedEmail!.Attempts).IsGreaterThan(0);
        await Assert.That(failedEmail.SentAt).IsNull();
        await Assert.That(failedEmail.LastError).Contains("Email.DeliveryFailed");
        await Assert.That(failedEmail.NextAttemptAt).IsGreaterThan(DateTime.UtcNow);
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

    private async ValueTask<JsonElement> WaitForEmailAsync(string recipient, string subject, CancellationToken cancellationToken)
    {
        DateTime timeoutAt = DateTime.UtcNow.AddSeconds(45);
        do
        {
            using HttpResponseMessage response = await thisApp.MailpitHttpClient.GetAsync("/api/v1/messages", cancellationToken);
            response.EnsureSuccessStatusCode();
            using JsonDocument messages = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            foreach(JsonElement message in messages.RootElement.GetProperty("messages").EnumerateArray())
            {
                bool recipientMatches = message.GetProperty("To").EnumerateArray()
                    .Any(address => address.GetProperty("Address").GetString() == recipient);
                if(recipientMatches && message.GetProperty("Subject").GetString() == subject)
                {
                    return message.Clone();
                }
            }
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
        while(DateTime.UtcNow < timeoutAt);

        EmailOutboxEntity? outboxItem = await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.Where(item => item.Recipient == recipient && item.Subject == subject)
                .OrderByDescending(item => item.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken));
        throw new TimeoutException(
            $"No email with subject '{subject}' was received for '{recipient}'. "
            + $"Outbox state: sent at {outboxItem?.SentAt}, attempts {outboxItem?.Attempts}, last error '{outboxItem?.LastError}'."
        );
    }
}
