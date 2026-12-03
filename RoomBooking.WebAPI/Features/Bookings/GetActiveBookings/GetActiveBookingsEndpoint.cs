using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Features.Bookings.Dtos;

namespace RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;

public static class GetActiveBookingsEndpoint
{
    public const string UrlPath = "/api/bookings/active";

    private static async Task<IResult> GetActiveBookings(
        [FromQuery] Guid roomId,
        [FromQuery] DateOnly day,
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        GetActiveBookingsQuery query = new(roomId, day);
        ErrorOr<IEnumerable<IBookingDto>> errorOrBookings = await mediator.Send(query, cancellationToken);
        return errorOrBookings.ToHttpResult();
    }
    public static void MapGetActiveBookingsEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, GetActiveBookings);
        builder.WithName(nameof(GetActiveBookings));
        builder.Produces<IEnumerable<IBookingDto>>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.AddAuthorizedBehaviorProductionProblems();
        builder.RequireAuthorization();
    }
}