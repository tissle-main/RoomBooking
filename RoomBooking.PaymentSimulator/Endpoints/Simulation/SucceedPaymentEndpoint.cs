using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

public static class SucceedPaymentEndpoint
{
    public const string UrlPath = "/sim/payments/{paymentId}/succeed";

    private static Task<IResult> SucceedPayment(
        [FromRoute] string paymentId,
        [FromQuery] bool? invalidSignature,
        [FromServices] PaymentStore store,
        [FromServices] WebhookSender sender,
        CancellationToken cancellationToken
    )
    {
        return PaymentEventDispatcher.SendNewEventAsync(
            paymentId, SimulatedEventTypes.Succeeded, "succeeded", invalidSignature ?? false, store, sender, cancellationToken
        );
    }
    public static void MapSucceedPaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, SucceedPayment);
        builder.WithName(nameof(SucceedPayment));
        builder.WithTags(EndpointTags.DemoCommands);
        builder.WithSummary("Send a signed payment.succeeded event. invalidSignature=true signs it with a wrong secret.");
        builder.Produces<DeliveryResult>(StatusCodes.Status200OK);
        builder.Produces(StatusCodes.Status404NotFound);
    }
}
