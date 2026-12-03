using System.Globalization;
using System.Text.RegularExpressions;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.WebAPI.Features.Email.Services;

public sealed partial class BookingEmailFactory(TimeProvider thisTimeProvider) : IBookingEmailFactory
{
    /// <summary>The subject is this prefix followed by the booking title.</summary>
    public const string ConfirmedSubjectPrefix = "Бронювання підтверджено - ";

    public EmailOutboxEntity Create(BookingEntity booking, RoomEntity room, string recipient)
    {
        DateTime now = thisTimeProvider.GetUtcNow().UtcDateTime;
        string startTime = booking.StartTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string endTime = booking.EndTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        string nl = Environment.NewLine;
        return new EmailOutboxEntity
        {
            Recipient = recipient,
            Subject = $"{ConfirmedSubjectPrefix}{ToSingleLine(booking.Title)}",
            Body = $"Ваше бронювання підтверджено.{nl}{nl}"
                   + $"Кімната: {room.Name}{nl}"
                   + $"Період бронювання (UTC): {startTime} - {endTime}{nl}"
                   + $"ID бронювання: {booking.Id}",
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
