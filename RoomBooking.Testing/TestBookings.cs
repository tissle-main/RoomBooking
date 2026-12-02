using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.Testing;

public static class TestBookings
{
    public const string Title = "Planning meeting";
    public static DateTimeOffset DefaultStart { get; } = new(2030, 1, 1, 10, 0, 0, TimeSpan.Zero);
    public static DateTimeOffset DefaultEnd { get; } = new(2030, 1, 1, 11, 0, 0, TimeSpan.Zero);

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
