using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.Testing;

public static class TestBookings
{
    public const string Title = "Planning meeting";
    public static DateTimeOffset DefaultStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    public static DateTimeOffset DefaultEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);
    /// <summary>A pending-payment hold that ended long ago.</summary>
    public static DateTime ExpiredPaymentAt { get; } = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    /// <summary>A pending-payment hold that is still active for every test run.</summary>
    public static DateTime ActivePaymentExpiresAt { get; } = new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A booking entity with fixed values; pass only what the test is about.</summary>
    public static BookingEntity Create(
        Guid roomId,
        Guid userId,
        DateTimeOffset? start = null,
        DateTimeOffset? end = null,
        BookingPaymentState paymentState = BookingPaymentState.NotRequired,
        DateTime? pendingPaymentExpiresAt = null,
        bool cancelled = false,
        string title = Title
    )
    {
        return new BookingEntity()
        {
            Title = title,
            StartTime = start ?? DefaultStart,
            EndTime = end ?? DefaultEnd,
            RoomId = roomId,
            UserId = userId,
            PaymentState = paymentState,
            PendingPaymentExpireAt = pendingPaymentExpiresAt ?? default,
            Cancelled = cancelled
        };
    }
}
