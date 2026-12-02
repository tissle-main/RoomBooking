using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Payments;

public static class GetPaymentEndpoint
{
    public const string UrlPath = "/payments/{paymentId}";

    private static IResult GetPayment([FromRoute] string paymentId, [FromServices] PaymentStore store)
    {
        return store.Find(paymentId) is SimulatedPayment payment ? Results.Ok(payment) : Results.NotFound();
    }
    public static void MapGetPaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, GetPayment);
        builder.WithName(nameof(GetPayment));
        builder.WithTags(EndpointTags.ProviderApi);
        builder.WithSummary($"Get one payment. Use '{EndpointTags.LatestPaymentId}' for the most recent one.");
        builder.Produces<SimulatedPayment>(StatusCodes.Status200OK);
        builder.Produces(StatusCodes.Status404NotFound);
    }
}
