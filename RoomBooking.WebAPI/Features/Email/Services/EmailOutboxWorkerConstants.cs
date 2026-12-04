namespace RoomBooking.WebAPI.Features.Email.Services;

internal static class EmailOutboxWorkerConstants
{
    public const int MaximumRetryDelaySeconds = 300;

    public static TimeSpan PollingInterval { get; } = TimeSpan.FromSeconds(2);
    /// <summary>The longest a worker waits for the SMTP server to take one email; then the attempt counts as failed.</summary>
    public static TimeSpan SendTimeout { get; } = TimeSpan.FromSeconds(60);
    /// <summary>
    /// How long a claimed email belongs to the worker that claimed it. Far longer than <see cref="SendTimeout"/>, so no other worker
    /// takes an email that is still being sent; after it, an email whose worker stopped is due again.
    /// </summary>
    public static TimeSpan ClaimDuration { get; } = TimeSpan.FromMinutes(5);
}
