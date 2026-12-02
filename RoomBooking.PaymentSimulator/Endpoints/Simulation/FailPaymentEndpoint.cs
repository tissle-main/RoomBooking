using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

public static class FailPaymentEndpoint
{
    public const string UrlPath = "/sim/payments/{paymentId}/fail";

    private static Task<IResult> FailPayment(
        [FromRoute] string paymentId,
        [FromQuery] bool? invalidSignature,
        [FromServices] PaymentStore store,
        [FromServices] WebhookSender sender,
        CancellationToken cancellationToken
    )
    {
        return PaymentEventDispatcher.SendNewEventAsync(
            paymentId, SimulatedEventTypes.Failed, "failed", invalidSignature ?? false, store, sender, cancellationToken
        );
    }
    public static void MapFailPaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, FailPayment);
        builder.WithName(nameof(FailPayment));
        builder.WithTags(EndpointTags.DemoCommands);
        builder.WithSummary("Send a signed payment.failed event. invalidSignature=true signs it with a wrong secret.");
        builder.Produces<DeliveryResult>(StatusCodes.Status200OK);
        builder.Produces(StatusCodes.Status404NotFound);
    }
}
