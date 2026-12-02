using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

/// <summary>
/// Resends the last event with the same event id: what a provider does when it did not see a 2xx answer.
/// </summary>
public static class RedeliverEventEndpoint
{
    public const string UrlPath = "/sim/payments/{paymentId}/redeliver";

    private static async Task<IResult> RedeliverEvent(
        [FromRoute] string paymentId,
        [FromServices] PaymentStore store,
        [FromServices] WebhookSender sender,
        CancellationToken cancellationToken
    )
    {
        if(store.Find(paymentId) is not SimulatedPayment payment)
        {
            return Results.NotFound();
        }
        SimulatedEvent? last;
        lock(payment)
        {
            last = payment.Events.LastOrDefault();
        }
        if(last is null)
        {
            return Results.Conflict(new { error = "No event has been sent for this payment yet." });
        }
        return Results.Ok(await sender.SendAsync(last, invalidSignature: false, cancellationToken));
    }
    public static void MapRedeliverEventEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, RedeliverEvent);
        builder.WithName(nameof(RedeliverEvent));
        builder.WithTags(EndpointTags.DemoCommands);
        builder.WithSummary("Resend the last event with the same event id.");
        builder.Produces<DeliveryResult>(StatusCodes.Status200OK);
        builder.Produces(StatusCodes.Status404NotFound);
        builder.Produces(StatusCodes.Status409Conflict);
    }
}
