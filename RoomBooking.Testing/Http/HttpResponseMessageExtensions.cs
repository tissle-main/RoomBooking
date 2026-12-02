using System.Net.Http.Json;

namespace RoomBooking.Testing;

internal static class HttpResponseMessageExtensions
{
    /// <summary>Reads the JSON body of a successful response; an error response gives <c>null</c>.</summary>
    public static async ValueTask<T?> ReadIfSuccessAsync<T>(this HttpResponseMessage message, CancellationToken cancellationToken)
    {
        return message.IsSuccessStatusCode
            ? await message.Content.ReadFromJsonAsync<T>(cancellationToken)
            : default;
    }
}
