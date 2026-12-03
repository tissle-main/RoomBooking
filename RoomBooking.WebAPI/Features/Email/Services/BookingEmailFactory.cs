using System.Globalization;
using System.Text.RegularExpressions;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed partial class BookingEmailFactory(TimeProvider thisTimeProvider) : IBookingEmailFactory
{
    public EmailOutboxEntity Create(BookingEntity booking, RoomEntity room, string recipient)
    {
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        string startTime = booking.StartTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string endTime = booking.EndTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        return new EmailOutboxEntity
        {
            Recipient = recipient,
            Subject = $"Booking confirmed - {ToSingleLine(booking.Title)}",
            Body = $"Your booking has been confirmed.{Environment.NewLine}{Environment.NewLine}"
                   + $"Room: {room.Name}{Environment.NewLine}"
                   + $"Booking period (UTC): {startTime} - {endTime}{Environment.NewLine}"
                   + $"Booking ID: {booking.Id}",
            CreatedAt = now,
            NextAttemptAt = now
        };
    }

    /// <summary>
    /// A mail subject cannot contain line breaks: <see cref="System.Net.Mail.MailMessage"/> rejects it, and the email would
    /// stay in the outbox retrying forever. Each line break (CRLF, CR or LF) becomes one space.
    /// </summary>
    private static string ToSingleLine(string text)
    {
        return LineBreak().Replace(text, " ");
    }

    [GeneratedRegex(@"\r\n|\r|\n")]
    private static partial Regex LineBreak();
}
