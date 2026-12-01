using System.Text;
using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Behaviors.Authorized;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;

public static class DownloadBookingCalendarEndpoint
{
    public const string UrlPath = "/api/bookings/{id:guid}/calendar.ics";

    private static async Task<IResult> DownloadBookingCalendar(
        [FromRoute] Guid id,
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<string> errorOrCalendar = await mediator.Send(new DownloadBookingCalendarCommand(id), cancellationToken);
        if(errorOrCalendar.IsError)
        {
            return errorOrCalendar.ToHttpResult();
        }

        return Results.File(Encoding.UTF8.GetBytes(errorOrCalendar.Value), "text/calendar", $"booking-{id}.ics");
    }
    public static void MapDownloadBookingCalendarEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, DownloadBookingCalendar);
        builder.WithName(nameof(DownloadBookingCalendar));
        builder.Produces(StatusCodes.Status200OK, contentType: "text/calendar");
        builder.ProducesProblem(StatusCodes.Status400BadRequest);
        builder.ProducesProblem(StatusCodes.Status403Forbidden);
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.AddAuthorizedBehaviorProductionProblems();
        builder.RequireAuthorization();
    }

    public static async ValueTask<HttpResponseMessage> SendDownloadBookingCalendar(
        this HttpClient httpClient,
        Guid bookingId,
        CancellationToken cancellationToken
    )
    {
        string url = UrlPath.Replace("{id:guid}", bookingId.ToString(), StringComparison.Ordinal);
        return await httpClient.GetAsync(url, cancellationToken);
    }
}
