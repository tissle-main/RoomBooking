using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

/// <summary>
/// Sends a failure that arrives after the success of the same payment, with a new event id and an earlier occurrence time.
/// </summary>
public static class LateFailPaymentEndpoint
{
    public const string UrlPath = "/sim/payments/{paymentId}/late-fail";

    private static async Task<IResult> LateFailPayment(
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
        SimulatedEvent webhookEvent = new(PaymentEventDispatcher.NewEventId(), payment.PaymentId, SimulatedEventTypes.Failed, payment.CreatedAt);
        lock(payment)
        {
            payment.Events.Add(webhookEvent);
        }
        return Results.Ok(await sender.SendAsync(webhookEvent, invalidSignature: false, cancellationToken));
    }
    public static void MapLateFailPaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, LateFailPayment);
        builder.WithName(nameof(LateFailPayment));
        builder.WithTags(EndpointTags.DemoCommands);
        builder.WithSummary("Send a payment.failed event with a new id after the payment succeeded.");
        builder.Produces<DeliveryResult>(StatusCodes.Status200OK);
        builder.Produces(StatusCodes.Status404NotFound);
    }
}
