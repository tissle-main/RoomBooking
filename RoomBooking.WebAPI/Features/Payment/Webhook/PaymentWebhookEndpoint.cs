using System.Text.Json;
using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Features.Payment.Services;

namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public static class PaymentWebhookEndpoint
{
    public const string UrlPath = "/api/payments/webhook";

    private static async Task<IResult> HandlePaymentWebhook(
        HttpRequest request,
        [FromServices] IWebhookSignatureVerifier verifier,
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        //The signature covers the exact bytes that were sent, so the body is read raw before any deserialization.
        using MemoryStream buffer = new();
        await request.Body.CopyToAsync(buffer, cancellationToken);
        byte[] body = buffer.ToArray();

        if(!verifier.IsValid(body, request.Headers[PaymentWebhookHeaders.Timestamp], request.Headers[PaymentWebhookHeaders.Signature]))
        {
            return Results.Problem(PaymentErrors.WebhookSignatureInvalid().ToProblemDetails());
        }

        PaymentWebhookEvent? webhookEvent;
        try
        {
            webhookEvent = JsonSerializer.Deserialize<PaymentWebhookEvent>(body, JsonSerializerOptions.Web);
        }
        catch(JsonException exception)
        {
            return Results.Problem(PaymentErrors.WebhookPayloadInvalid(exception.Message).ToProblemDetails());
        }
        if(webhookEvent is null)
        {
            return Results.Problem(PaymentErrors.WebhookPayloadInvalid("The body is empty.").ToProblemDetails());
        }

        ErrorOr<PaymentWebhookResponse> result = await mediator.Send(
            new HandlePaymentWebhookCommand(webhookEvent.EventId, webhookEvent.PaymentId, webhookEvent.Type, webhookEvent.OccurredAt),
            cancellationToken
        );
        return result.ToHttpResult();
    }
    public static void MapPaymentWebhookEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, HandlePaymentWebhook);
        builder.WithName(nameof(HandlePaymentWebhook));
        builder.Accepts<PaymentWebhookEvent>("application/json");
        builder.Produces<PaymentWebhookResponse>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status401Unauthorized);
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.ProducesProblem(StatusCodes.Status409Conflict);
        builder.ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);
        builder.AllowAnonymous();
    }
}
