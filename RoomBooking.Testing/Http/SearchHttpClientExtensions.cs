using System.Net.Http.Json;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Search.SearchRooms;
using RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

namespace RoomBooking.Testing;

/// <summary>Calls the room search endpoints. The <c>AndRead</c> variants also read the body of a successful response.</summary>
public static class SearchHttpClientExtensions
{
    public static async ValueTask<HttpResponseMessage> SendSearchRoomsAsync(
        this HttpClient httpClient,
        CancellationToken cancellationToken,
        string? name = null,
        int? minCapacity = null,
        bool? isFree = null,
        params RoomEquipmentCode[] equipment
    )
    {
        return await httpClient.SendSearchRoomsAsync(name, minCapacity, equipment.Select(code => code.ToString()).ToArray(), cancellationToken, isFree);
    }
    /// <summary>Sends the equipment codes as written, so tests can send unknown ones.</summary>
    public static async ValueTask<HttpResponseMessage> SendSearchRoomsAsync(
        this HttpClient httpClient,
        string? name,
        int? minCapacity,
        string[] equipment,
        CancellationToken cancellationToken,
        bool? isFree = null
    )
    {
        List<string> parameters = [];
        if(name is not null)
        {
            parameters.Add($"name={Uri.EscapeDataString(name)}");
        }
        if(minCapacity is int capacity)
        {
            parameters.Add($"minCapacity={capacity}");
        }
        parameters.AddRange(equipment.Select(code => $"equipment={Uri.EscapeDataString(code)}"));
        if(isFree is bool free)
        {
            parameters.Add($"isFree={(free ? "true" : "false")}");
        }
        string query = parameters.Count == 0 ? "" : "?" + string.Join('&', parameters);
        return await httpClient.GetAsync(SearchRoomsEndpoint.UrlPath + query, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, RoomDto[]? Rooms)> SendSearchRoomsAndReadAsync(
        this HttpClient httpClient,
        CancellationToken cancellationToken,
        string? name = null,
        int? minCapacity = null,
        bool? isFree = null,
        params RoomEquipmentCode[] equipment
    )
    {
        HttpResponseMessage message = await httpClient.SendSearchRoomsAsync(cancellationToken, name, minCapacity, isFree, equipment);
        return (message, await message.ReadIfSuccessAsync<RoomDto[]>(cancellationToken));
    }

    public static async ValueTask<HttpResponseMessage> SendRebuildRoomSearchIndexAsync(this HttpClient httpClient, CancellationToken cancellationToken)
    {
        return await httpClient.PostAsync(RebuildRoomSearchIndexEndpoint.UrlPath, content: null, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, RebuildRoomSearchIndexResponse? Response)> SendRebuildRoomSearchIndexAndReadAsync(
        this HttpClient httpClient,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);
        return (message, await message.ReadIfSuccessAsync<RebuildRoomSearchIndexResponse>(cancellationToken));
    }
}
