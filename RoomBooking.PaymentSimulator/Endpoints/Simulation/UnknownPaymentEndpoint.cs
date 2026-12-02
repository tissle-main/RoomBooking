using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

/// <summary>
/// Sends a correctly signed event for a payment id that Room Booking never created.
/// </summary>
public static class UnknownPaymentEndpoint
{
    public const string UrlPath = "/sim/unknown-payment";

    private static async Task<IResult> SendUnknownPayment([FromServices] WebhookSender sender, CancellationToken cancellationToken)
    {
        SimulatedEvent webhookEvent = new(
            PaymentEventDispatcher.NewEventId(),
            $"pay_unknown_{Guid.NewGuid():N}",
            SimulatedEventTypes.Succeeded,
            DateTimeOffset.UtcNow
        );
        return Results.Ok(await sender.SendAsync(webhookEvent, invalidSignature: false, cancellationToken));
    }
    public static void MapUnknownPaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, SendUnknownPayment);
        builder.WithName(nameof(SendUnknownPayment));
        builder.WithTags(EndpointTags.DemoCommands);
        builder.WithSummary("Send a correctly signed event for a payment id that Room Booking does not know.");
        builder.Produces<DeliveryResult>(StatusCodes.Status200OK);
    }
}
