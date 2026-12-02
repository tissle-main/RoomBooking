using Microsoft.Extensions.Time.Testing;

namespace RoomBooking.Testing;

/// <summary>A clock tests move by hand, so time-dependent rules can be checked at exact moments.</summary>
public static class TestClock
{
    /// <summary>An hour before <see cref="TestBookings.DefaultStart"/>, so default bookings are in the future.</summary>
    public static DateTimeOffset Start { get; } = new(2030, 1, 1, 9, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider Create()
    {
        return new FakeTimeProvider(Start);
    }

    /// <summary>A clock that shows <paramref name="utcNow"/>.</summary>
    public static FakeTimeProvider At(DateTime utcNow)
    {
        return new FakeTimeProvider(new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)));
    }

    public static DateTime UtcNow(this TimeProvider timeProvider)
    {
        return timeProvider.GetUtcNow().UtcDateTime;
    }
}
