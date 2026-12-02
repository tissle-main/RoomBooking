using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Payments;

public static class GetPaymentsEndpoint
{
    public const string UrlPath = "/payments";

    private static IResult GetPayments([FromServices] PaymentStore store)
    {
        return Results.Ok(store.GetAll());
    }
    public static void MapGetPaymentsEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, GetPayments);
        builder.WithName(nameof(GetPayments));
        builder.WithTags(EndpointTags.ProviderApi);
        builder.WithSummary("List payments with the events sent for them, newest first.");
        builder.Produces<IEnumerable<SimulatedPayment>>(StatusCodes.Status200OK);
    }
}
