using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.PaymentSimulator.Endpoints.Payments;

/// <summary>
/// Provider API used by Room Booking: accepts a payment and returns its id. The result is sent later via webhook.
/// </summary>
public static class CreatePaymentEndpoint
{
    public const string UrlPath = "/payments";
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    private static IResult CreatePayment(
        [FromBody] CreatePaymentRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        [FromServices] PaymentStore store
    )
    {
        if(string.IsNullOrWhiteSpace(request.Reference) || request.Amount < 0 || string.IsNullOrWhiteSpace(request.Currency))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["request"] = ["Reference, a non-negative amount and currency are required."]
            });
        }
        SimulatedPayment payment = store.Create(idempotencyKey, request.Reference, request.Amount, request.Currency);
        return Results.Created($"{UrlPath}/{payment.PaymentId}", new CreatePaymentResponse(payment.PaymentId, payment.Status));
    }
    public static void MapCreatePaymentEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, CreatePayment);
        builder.WithName(nameof(CreatePayment));
        builder.WithTags(EndpointTags.ProviderApi);
        builder.WithSummary("Register a payment (called by Room Booking). No result is sent until a demo command asks for it.");
        builder.Produces<CreatePaymentResponse>(StatusCodes.Status201Created);
        builder.ProducesValidationProblem();
    }
}
