using ErrorOr;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.EmailOutbox;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed class EmailOutboxWorker(
    IServiceScopeFactory scopeFactory,
    IEmailSender emailSender,
    ILogger<EmailOutboxWorker> logger,
    TimeProvider timeProvider
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Email outbox worker started. SMTP configured: {SmtpConfigured}", emailSender.IsConfigured);
        }
        using PeriodicTimer timer = new(EmailOutboxWorkerConstants.PollingInterval, timeProvider);
        do
        {
            if(emailSender.IsConfigured)
            {
                try
                {
                    await ProcessNextAsync(stoppingToken);
                }
                catch(Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    //An unhandled exception in a BackgroundService stops the whole API, so one bad iteration must not escape.
                    logger.LogError(exception, "Email outbox iteration failed.");
                }
            }
        }
        while(await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Claims the oldest due email, sends it, and records the result, or schedules its next attempt if sending fails.
    /// <para>
    /// Every Web API instance runs this worker on the same table, so an email is first claimed with one statement: the row is updated
    /// with a new claim id and <see cref="EmailOutboxWorkerConstants.ClaimDuration"/> ahead, and returned. <c>READPAST</c> lets a
    /// worker skip a row another one is claiming at that moment and take the next one. Only the worker holding the claim records the
    /// result, and recording it releases the claim. A worker that stops while sending leaves its claim to expire, and then the
    /// email is due again for any worker. Sending is limited to <see cref="EmailOutboxWorkerConstants.SendTimeout"/>, far less than
    /// the claim, so a slow send does not let a second worker take the same email.
    /// </para>
    /// <para>
    /// Delivery stays at least once: a worker that sent the email and stopped before recording it leaves it to be sent again.
    /// </para>
    /// </summary>
    internal async Task ProcessNextAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Guid claimId = Guid.NewGuid();
        EmailOutboxEntity? email = await ClaimNextAsync(dbContext, claimId, cancellationToken);
        if(email is null)
        {
            return;
        }

        ErrorOr<Success> sendResult = await SendWithTimeoutAsync(email, cancellationToken);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        int recorded;
        if(sendResult.IsError)
        {
            int attempts = email.Attempts + 1;
            string error = string.Join(Environment.NewLine, sendResult.Errors.Select(item => $"{item.Code}: {item.Description}"));
            string lastError = error.Length <= EmailOutboxEntityConstraints.LastErrorMaxLength
                ? error
                : error[..EmailOutboxEntityConstraints.LastErrorMaxLength];
            TimeSpan retryDelay = GetRetryDelay(attempts);
            DateTime nextAttemptAt = now.Add(retryDelay);
            recorded = await OwnClaim(dbContext, email.Id, claimId).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Attempts, attempts)
                .SetProperty(item => item.LastError, lastError)
                .SetProperty(item => item.NextAttemptAt, nextAttemptAt)
                .SetProperty(item => item.ClaimId, (Guid?)null)
                .SetProperty(item => item.ClaimedUntil, (DateTime?)null), CancellationToken.None);
            logger.LogError("Failed to send outbox email {EmailId}: {DeliveryError}; retrying in {RetryDelaySeconds} seconds", email.Id, error, retryDelay.TotalSeconds);
        }
        else
        {
            //Recorded even if the worker is stopping: the email has been sent.
            recorded = await OwnClaim(dbContext, email.Id, claimId).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.SentAt, now)
                .SetProperty(item => item.LastError, (string?)null)
                .SetProperty(item => item.ClaimId, (Guid?)null)
                .SetProperty(item => item.ClaimedUntil, (DateTime?)null), CancellationToken.None);
        }

        if(recorded == 0)
        {
            logger.LogWarning(
                "Outbox email {EmailId} was claimed by another worker after this worker's claim expired; its result was not recorded.",
                email.Id
            );
        }
    }

    /// <summary>Claims the oldest due email that no worker holds, in one statement, and returns it as stored with the new claim.</summary>
    private async Task<EmailOutboxEntity?> ClaimNextAsync(AppDbContext dbContext, Guid claimId, CancellationToken cancellationToken)
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime claimedUntil = now.Add(EmailOutboxWorkerConstants.ClaimDuration);
        List<EmailOutboxEntity> claimed = await dbContext.EmailOutbox
            .FromSql($"""
                WITH [next] AS (
                    SELECT TOP (1) *
                    FROM [EmailOutbox] WITH (UPDLOCK, READPAST, ROWLOCK)
                    WHERE [SentAt] IS NULL
                      AND [NextAttemptAt] <= {now}
                      AND ([ClaimedUntil] IS NULL OR [ClaimedUntil] <= {now})
                    ORDER BY [CreatedAt]
                )
                UPDATE [next]
                SET [ClaimId] = {claimId}, [ClaimedUntil] = {claimedUntil}
                OUTPUT [inserted].*
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return claimed.SingleOrDefault();
    }

    private static IQueryable<EmailOutboxEntity> OwnClaim(AppDbContext dbContext, Guid emailId, Guid claimId)
    {
        return dbContext.EmailOutbox.Where(item => item.Id == emailId && item.ClaimId == claimId);
    }

    private async Task<ErrorOr<Success>> SendWithTimeoutAsync(EmailOutboxEntity email, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = new(EmailOutboxWorkerConstants.SendTimeout, timeProvider);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await emailSender.SendAsync(email, linked.Token);
        }
        catch(OperationCanceledException) when(timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return EmailErrors.DeliveryFailed($"sending did not finish within {EmailOutboxWorkerConstants.SendTimeout.TotalSeconds} seconds");
        }
    }

    /// <summary>
    /// 2, 4, 8, ... seconds, doubling with each failed attempt until <see cref="EmailOutboxWorkerConstants.MaximumRetryDelaySeconds"/>.
    /// </summary>
    internal static TimeSpan GetRetryDelay(int attempts)
    {
        //A double does not overflow: a huge power becomes infinity, and the limit still applies.
        double delaySeconds = Math.Pow(2, attempts);
        return TimeSpan.FromSeconds(Math.Min(EmailOutboxWorkerConstants.MaximumRetryDelaySeconds, delaySeconds));
    }
}
