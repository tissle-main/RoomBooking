using FluentValidation;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Payment.Webhook;

public sealed class HandlePaymentWebhookCommandValidator : AbstractValidator<HandlePaymentWebhookCommand>
{
    public HandlePaymentWebhookCommandValidator()
    {
        base.RuleFor(c => c.EventId).NotEmpty().MaximumLength(PaymentEntityConstraints.ProviderEventIdMaxLength);
        base.RuleFor(c => c.PaymentId).NotEmpty().MaximumLength(PaymentEntityConstraints.ProviderPaymentIdMaxLength);
        base.RuleFor(c => c.Type).Must(type => type is PaymentWebhookEventTypes.Succeeded or PaymentWebhookEventTypes.Failed)
            .WithMessage($"Type must be '{PaymentWebhookEventTypes.Succeeded}' or '{PaymentWebhookEventTypes.Failed}'.");
    }
}
