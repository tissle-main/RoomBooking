using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Behaviors.Validation;
using RoomBooking.WebAPI.Features.Bookings.Dtos;

namespace RoomBooking.WebAPI.Features.Bookings.CreateBooking;

public static class CreateBookingEndpoint
{
    public const string UrlPath = "/api/bookings/new";

    private static async Task<IResult> CreateBooking(
        [FromBody] CreateBookingCommand command,
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<BookingDto> errorOrBooking = await mediator.Send(command, cancellationToken);
        return errorOrBooking.ToHttpResult();
    }
    public static void MapCreateBookingEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, CreateBooking);
        builder.WithName(nameof(CreateBooking));
        builder.Produces<BookingDto>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.ProducesProblem(StatusCodes.Status409Conflict);
        builder.AddValidationBehaviorProductionProblems();
        builder.AddAuthorizedBehaviorProductionProblems();
        builder.RequireAuthorization();
    }
}
