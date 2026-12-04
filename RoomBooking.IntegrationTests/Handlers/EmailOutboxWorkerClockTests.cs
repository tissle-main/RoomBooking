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

    /// <summary>How long a test waits for a worker it started; a worker still running then is a failure, not a hang.</summary>
    private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Holds every send until <see cref="Release"/> (or until the send is cancelled), so two workers can be caught in the middle
    /// of sending. Counts sends per email. With <paramref name="ignoresCancellation"/> it waits for the release only, like a stalled
    /// process that no longer reacts to the send timeout.
    /// </summary>
    private sealed class GatedEmailSender(bool ignoresCancellation = false) : IEmailSender
    {
        private readonly TaskCompletionSource thisGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource thisFirstSend = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public System.Collections.Concurrent.ConcurrentQueue<Guid> SentIds { get; } = new();
        public bool IsConfigured => true;
        /// <summary>Completes when the first send has started.</summary>
        public Task FirstSendStarted => thisFirstSend.Task;

        public void Release() => thisGate.TrySetResult();

        public async Task<ErrorOr<Success>> SendAsync(EmailOutboxEntity email, CancellationToken cancellationToken)
        {
            SentIds.Enqueue(email.Id);
            thisFirstSend.TrySetResult();
            await (ignoresCancellation ? thisGate.Task : thisGate.Task.WaitAsync(cancellationToken));
            return Result.Success;
        }
    }

    /// <summary>
    /// Two Web API instances run the worker on one table. Both workers start while the first is still sending: the second does
    /// not get the same email, because the first one claimed it.
    /// </summary>
    [Test]
    public async ValueTask Process_ShouldSendEmailOnce_WhenTwoWorkersRunAtOnce(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        GatedEmailSender sender = new();

        //Act
        Task first = ProcessNextAsync(sender, clock, cancellationToken).AsTask();
        await sender.FirstSendStarted.WaitAsync(WorkerTimeout, cancellationToken);
        Task second = ProcessNextAsync(sender, clock, cancellationToken).AsTask();
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        sender.Release();
        await Task.WhenAll(first, second).WaitAsync(WorkerTimeout, cancellationToken);

        //Assert
        await Assert.That(sender.SentIds.ToArray()).IsEquivalentTo([emailId]);
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.ClaimId).IsNull();
        await Assert.That(email.ClaimedUntil).IsNull();
    }

    /// <summary>Two workers released at the same moment over several due emails: every email is sent exactly once.</summary>
    [Test]
    public async ValueTask Process_ShouldSendEveryEmailOnce_WhenTwoWorkersDrainQueue(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        await thisApp.ResetAsync(cancellationToken);
        Guid[] emailIds = new Guid[10];
        for(int index = 0; index < emailIds.Length; index++)
        {
            emailIds[index] = await InsertEmailAsync(clock.UtcNow(), cancellationToken);
        }
        GatedEmailSender sender = new();
        sender.Release();

        //Act
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            for(int round = 0; round < emailIds.Length; round++)
            {
                await ProcessNextAsync(sender, clock, cancellationToken);
            }
        }, cancellationToken)));

        //Assert
        await Assert.That(sender.SentIds.Order().ToArray()).IsEquivalentTo(emailIds.Order().ToArray());
        int unsent = await thisApp.ExecuteDbContextAsync(async db => await db.EmailOutbox.CountAsync(e => e.SentAt == null, cancellationToken));
        await Assert.That(unsent).IsEqualTo(0);
    }

    /// <summary>A worker that claimed the email and stopped leaves it to its claim's end; then another worker sends it.</summary>
    [Test]
    public async ValueTask Process_ShouldSendEmail_AfterClaimOfStoppedWorkerExpires(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            EmailOutboxEntity stored = await db.EmailOutbox.SingleAsync(e => e.Id == emailId, cancellationToken);
            stored.ClaimId = Guid.NewGuid();
            stored.ClaimedUntil = clock.UtcNow().AddMinutes(5);
            await db.SaveChangesAsync(cancellationToken);
        });
        FakeEmailSender sender = new(succeeds: true);

        //Act
        await ProcessNextAsync(sender, clock, cancellationToken);
        int sendsWhileClaimed = sender.SendCount;
        clock.Advance(TimeSpan.FromMinutes(5));
        await ProcessNextAsync(sender, clock, cancellationToken);

        //Assert
        await Assert.That(sendsWhileClaimed).IsEqualTo(0);
        await Assert.That(sender.SendCount).IsEqualTo(1);
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.ClaimId).IsNull();
    }

    /// <summary>
    /// The first worker's send outlives its claim (a stalled process that ignores the send timeout): the second
    /// worker takes the email and sends it, and the first one's late result does not overwrite what the second recorded.
    /// </summary>
    [Test]
    public async ValueTask Process_ShouldNotRecordResult_WhenClaimWasTakenOver(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        GatedEmailSender stalled = new(ignoresCancellation: true);
        Task first = ProcessNextAsync(stalled, clock, cancellationToken).AsTask();
        await stalled.FirstSendStarted.WaitAsync(WorkerTimeout, cancellationToken);
        //Past the claim; the stalled send ignores its timeout.
        clock.Advance(TimeSpan.FromMinutes(5));
        FakeEmailSender second = new(succeeds: true);

        //Act
        await ProcessNextAsync(second, clock, cancellationToken);
        stalled.Release();
        await first.WaitAsync(WorkerTimeout, cancellationToken);

        //Assert
        await Assert.That(second.SendCount).IsEqualTo(1);
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsEqualTo(clock.UtcNow());
        await Assert.That(email.Attempts).IsEqualTo(0);
        await Assert.That(email.LastError).IsNull();
        await Assert.That(email.ClaimId).IsNull();
    }

    [Test]
    public async ValueTask Process_ShouldCountFailureAndReleaseClaim_WhenSendingTimesOut(CancellationToken cancellationToken)
    {
        //Arrange
        FakeTimeProvider clock = TestClock.Create();
        Guid emailId = await AddEmailAsync(dueAt: clock.UtcNow(), cancellationToken);
        GatedEmailSender hanging = new();

        //Act
        Task processing = ProcessNextAsync(hanging, clock, cancellationToken).AsTask();
        await hanging.FirstSendStarted.WaitAsync(WorkerTimeout, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(60));
        //A worker without the send timeout would wait here forever; the limit turns that into a failure.
        await processing.WaitAsync(WorkerTimeout, cancellationToken);

        //Assert
        EmailOutboxEntity email = await GetEmailAsync(emailId, cancellationToken);
        await Assert.That(email.SentAt).IsNull();
        await Assert.That(email.Attempts).IsEqualTo(1);
        await Assert.That(email.LastError).Contains("60 seconds");
        await Assert.That(email.NextAttemptAt).IsEqualTo(clock.UtcNow().AddSeconds(2));
        await Assert.That(email.ClaimId).IsNull();
        await Assert.That(email.ClaimedUntil).IsNull();
    }

    private async ValueTask<Guid> AddEmailAsync(DateTime dueAt, CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        return await InsertEmailAsync(dueAt, cancellationToken);
    }

    private async ValueTask<Guid> InsertEmailAsync(DateTime dueAt, CancellationToken cancellationToken)
    {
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
