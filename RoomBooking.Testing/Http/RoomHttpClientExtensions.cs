using System.Net.Http.Json;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Rooms.GetRooms;

namespace RoomBooking.Testing;

public static class RoomHttpClientExtensions
{
    public static async ValueTask<RoomDto[]?> GetRoomsAsync(this HttpClient httpClient, CancellationToken cancellationToken)
    {
        return await httpClient.GetFromJsonAsync<RoomDto[]>(GetRoomsEndpoint.UrlPath, cancellationToken);
    }
}
