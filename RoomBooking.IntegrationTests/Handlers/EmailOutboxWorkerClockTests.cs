using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.IntegrationTests.Handlers;

/// <summary>
/// Runs one iteration of the outbox worker in the test process with a <see cref="FakeTimeProvider"/>.
/// The emails are due in 2030 by the test clock, so the worker inside the running Web API never picks them up.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class EmailOutboxWorkerClockTests(AppFixture thisApp)
{
    private sealed class FakeEmailSender(bool succeeds) : IEmailSender
    {
        public int SendCount { get; private set; }
        public bool IsConfigured => true;

        public Task<ErrorOr<Success>> SendAsync(EmailOutboxEntity email, CancellationToken cancellationToken)
        {
            SendCount++;
            return Task.FromResult<ErrorOr<Success>>(succeeds ? Result.Success : Error.Failure("Email.DeliveryFailed", "SMTP is down."));
        }
    }

    [Test]
    public async ValueTask Process_ShouldMarkEmailSentAtCurrentTime_WhenDeliverySucceeds(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        FakeEmailSender sender = new(succeeds: true);

        //Act
        await ProcessNextAsync(sender, clock, cancellationToken);

        //Assert
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.Attempts).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Process_ShouldScheduleRetryTwoSecondsLater_WhenFirstDeliveryFails(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        FakeEmailSender sender = new(succeeds: false);

        //Act
        await ProcessNextAsync(sender, clock, cancellationToken);

        //Assert
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsNull();
        await Assert.That(email.Attempts).IsEqualTo(1);
        await Assert.That(email.NextAttemptAt).IsEqualTo(clock.UtcNow().AddSeconds(2));
        await Assert.That(email.LastError).Contains("Email.DeliveryFailed");
    }

    [Test]
    public async ValueTask Process_ShouldWaitUntilNextAttempt_BeforeSendingAgain(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow().AddSeconds(2), cancellationToken);
        FakeEmailSender sender = new(succeeds: true);

        //Act
        await ProcessNextAsync(sender, clock, cancellationToken);
        int sendsBeforeDue = sender.SendCount;
        clock.Advance(TimeSpan.FromSeconds(2));
        await ProcessNextAsync(sender, clock, cancellationToken);

        //Assert
        await Assert.That(sendsBeforeDue).IsEqualTo(0);
        await Assert.That(sender.SendCount).IsEqualTo(1);
        await Assert.That((await GetEmailAsync(emailId, cancellationToken)).SentAt).IsEqualTo(clock.UtcNow());
    }

    private async ValueTask<Guid> AddEmailAsync(DateTime dueAt, CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        EmailOutboxEntity email = new()
        {
            Recipient = TestUsers.UniqueEmail(),
            Subject = "Outbox clock test",
            Body = "Body",
            CreatedAt = TestClock.Start.UtcDateTime,
            NextAttemptAt = dueAt
        };
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.EmailOutbox.AddAsync(email, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return email.Id;
    }

    private async ValueTask ProcessNextAsync(IEmailSender sender, TimeProvider clock, CancellationToken cancellationToken)
    {
        ServiceCollection services = new();
        services.AddScoped(_ => thisApp.CreateDbContext());
        await using ServiceProvider provider = services.BuildServiceProvider();
        EmailOutboxWorker worker = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            sender,
            NullLogger<EmailOutboxWorker>.Instance,
            clock
        );
        await worker.ProcessNextAsync(cancellationToken);
    }

    private async ValueTask<EmailOutboxEntity> GetEmailAsync(Guid emailId, CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.EmailOutbox.AsNoTracking().SingleAsync(item => item.Id == emailId, cancellationToken));
    }
}
