using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Features.Auth;

namespace RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

public static class RebuildRoomSearchIndexEndpoint
{
    public const string UrlPath = "/api/search/rooms/rebuild";

    private static async Task<IResult> RebuildRoomSearchIndex([FromServices] IMediator mediator, CancellationToken cancellationToken)
    {
        ErrorOr<RebuildRoomSearchIndexResponse> result = await mediator.Send(new RebuildRoomSearchIndexCommand(), cancellationToken);
        return result.ToHttpResult();
    }
    public static void MapRebuildRoomSearchIndexEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, RebuildRoomSearchIndex);
        builder.WithName(nameof(RebuildRoomSearchIndex));
        builder.Produces<RebuildRoomSearchIndexResponse>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status401Unauthorized);
        builder.ProducesProblem(StatusCodes.Status403Forbidden);
        builder.ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        builder.RequireAuthorization(AuthPolicies.Admin);
    }
}
