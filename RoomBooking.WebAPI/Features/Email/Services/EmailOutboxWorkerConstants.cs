namespace RoomBooking.WebAPI.Features.Email.Services;

internal static class EmailOutboxWorkerConstants
{
    public const int MaximumRetryDelaySeconds = 300;
    public const int MaximumRetryExponent = 8;

    public static TimeSpan PollingInterval { get; } = TimeSpan.FromSeconds(2);
}
