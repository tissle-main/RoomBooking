using ErrorOr;

namespace RoomBooking.WebAPI.Features.Payment;

public static class PaymentErrors
{
    public const string PaymentInProgressErrorCode = "Payment.InProgress";
    public const string PaymentProviderUnavailableErrorCode = "Payment.ProviderUnavailable";
    public const string PaymentNotFoundErrorCode = "Payment.NotFound";
    public const string WebhookSignatureInvalidErrorCode = "Payment.WebhookSignatureInvalid";
    public const string WebhookPayloadInvalidErrorCode = "Payment.WebhookPayloadInvalid";
    public const string PaymentConcurrentUpdateErrorCode = "Payment.ConcurrentUpdate";

    public static Error PaymentInProgress(Guid bookingId)
    {
        return Error.Conflict(PaymentInProgressErrorCode, $"Booking '{bookingId}' already has a payment attempt waiting for the provider result.");
    }
    public static Error PaymentProviderUnavailable(string detail)
    {
        return Error.Failure(PaymentProviderUnavailableErrorCode, $"The payment provider did not accept the payment: {detail}");
    }
    public static Error PaymentNotFound(string providerPaymentId)
    {
        return Error.NotFound(PaymentNotFoundErrorCode, $"Payment '{providerPaymentId}' is unknown.");
    }
    public static Error WebhookSignatureInvalid()
    {
        return Error.Unauthorized(WebhookSignatureInvalidErrorCode, "The webhook signature is missing, expired, or invalid.");
    }
    public static Error WebhookPayloadInvalid(string detail)
    {
        return Error.Validation(WebhookPayloadInvalidErrorCode, detail);
    }
    public static Error PaymentConcurrentUpdate(string providerPaymentId)
    {
        return Error.Conflict(PaymentConcurrentUpdateErrorCode, $"Payment '{providerPaymentId}' was updated concurrently. Retry the delivery.");
    }
}
