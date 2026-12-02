using System.Globalization;
using System.Net.Http.Json;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;

namespace RoomBooking.Testing;

/// <summary>Calls the booking endpoints. The <c>AndRead</c> variants also read the body of a successful response.</summary>
public static class BookingHttpClientExtensions
{
    public static async ValueTask<HttpResponseMessage> SendCreateBookingAsync(
        this HttpClient httpClient,
        CreateBookingCommand command,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PostAsJsonAsync(CreateBookingEndpoint.UrlPath, command, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, BookingDto? Booking)> SendCreateBookingAndReadAsync(
        this HttpClient httpClient,
        CreateBookingCommand command,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendCreateBookingAsync(command, cancellationToken);
        return (message, await message.ReadIfSuccessAsync<BookingDto>(cancellationToken));
    }

    public static async ValueTask<HttpResponseMessage> SendCancelBookingAsync(
        this HttpClient httpClient,
        CancelBookingCommand command,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PatchAsync(WithBookingId(CancelBookingEndpoint.UrlPath, command.BookingId), content: null, cancellationToken);
    }

    public static async ValueTask<HttpResponseMessage> SendPayForBookingAsync(
        this HttpClient httpClient,
        PayForBookingCommand command,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PostAsJsonAsync(PayForBookingEndpoint.UrlPath, command, cancellationToken);
    }

    public static async ValueTask<HttpResponseMessage> SendDownloadBookingCalendarAsync(
        this HttpClient httpClient,
        Guid bookingId,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.GetAsync(WithBookingId(DownloadBookingCalendarEndpoint.UrlPath, bookingId), cancellationToken);
    }

    public static async ValueTask<HttpResponseMessage> SendGetActiveBookingsAsync(
        this HttpClient httpClient,
        GetActiveBookingsQuery query,
        CancellationToken cancellationToken
    )
    {
        string day = query.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return await httpClient.GetAsync($"{GetActiveBookingsEndpoint.UrlPath}?roomId={query.RoomId}&day={day}", cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, IBookingDto[]? Bookings)> SendGetActiveBookingsAndReadAsync(
        this HttpClient httpClient,
        GetActiveBookingsQuery query,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendGetActiveBookingsAsync(query, cancellationToken);
        return (message, await message.ReadIfSuccessAsync<IBookingDto[]>(cancellationToken));
    }

    private static string WithBookingId(string urlTemplate, Guid bookingId)
    {
        return urlTemplate.Replace("{id:guid}", bookingId.ToString(), StringComparison.Ordinal);
    }
}
