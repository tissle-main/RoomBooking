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
                catch(DbUpdateConcurrencyException exception)
                {
                    //The outbox row was deleted or changed while it was being sent.
                    logger.LogWarning(exception, "Outbox email changed while it was being processed; skipping it.");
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

    /// <summary>Sends the oldest due email, or schedules its next attempt if sending fails.</summary>
    internal async Task ProcessNextAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        EmailOutboxEntity? email = await dbContext.EmailOutbox
            .Where(item => item.SentAt == null && item.NextAttemptAt <= now)
            .OrderBy(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if(email is null)
        {
            return;
        }

        ErrorOr<Success> sendResult = await emailSender.SendAsync(email, cancellationToken);
        if(sendResult.IsError)
        {
            email.Attempts++;
            string error = string.Join(Environment.NewLine, sendResult.Errors.Select(item => $"{item.Code}: {item.Description}"));
            email.LastError = error.Length <= EmailOutboxEntityConstraints.LastErrorMaxLength
                ? error
                : error[..EmailOutboxEntityConstraints.LastErrorMaxLength];
            TimeSpan retryDelay = GetRetryDelay(email.Attempts);
            email.NextAttemptAt = timeProvider.GetUtcNow().UtcDateTime.Add(retryDelay);
            logger.LogError("Failed to send outbox email {EmailId}: {DeliveryError}; retrying in {RetryDelaySeconds} seconds", email.Id, error, retryDelay.TotalSeconds);
        }
        else
        {
            email.SentAt = timeProvider.GetUtcNow().UtcDateTime;
            email.LastError = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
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
