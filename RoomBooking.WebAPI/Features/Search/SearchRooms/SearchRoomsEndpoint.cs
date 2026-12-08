using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Behaviors.Validation;
using RoomBooking.WebAPI.Features.Rooms.Dtos;

namespace RoomBooking.WebAPI.Features.Search.SearchRooms;

public static class SearchRoomsEndpoint
{
    public const string UrlPath = "/api/rooms/search";

    /// <summary><c>GET /api/rooms/search?name=Орбіта&amp;minCapacity=8&amp;equipment=Camera&amp;equipment=Screen&amp;isFree=false</c></summary>
    private static async Task<IResult> SearchRooms(
        [FromQuery] string? name,
        [FromQuery] int? minCapacity,
        [FromQuery] string[]? equipment,
        [FromQuery] bool? isFree,
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<RoomDto[]> errorOrRooms = await mediator.Send(new SearchRoomsQuery(name, minCapacity, equipment, isFree), cancellationToken);
        return errorOrRooms.ToHttpResult();
    }
    public static void MapSearchRoomsEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, SearchRooms);
        builder.WithName(nameof(SearchRooms));
        builder.Produces<RoomDto[]>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        builder.AddValidationBehaviorProductionProblems();
    }
}
