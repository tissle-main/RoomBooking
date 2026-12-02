using ErrorOr;
using Mediator;

namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public sealed record class HandlePaymentWebhookCommand(string EventId, string PaymentId, string Type, DateTimeOffset OccurredAt)
    : ICommand<ErrorOr<PaymentWebhookResponse>>;
