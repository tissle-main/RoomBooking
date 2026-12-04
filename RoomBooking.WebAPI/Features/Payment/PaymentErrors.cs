using ErrorOr;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Features.Payment;

public static class PaymentErrors
{
    public const string PaymentInProgressErrorCode = "Payment.InProgress";
    public const string PaymentProviderUnavailableErrorCode = "Payment.ProviderUnavailable";
    public const string PaymentProviderTimeoutErrorCode = "Payment.ProviderTimeout";
    public const string PaymentProviderResultUnknownErrorCode = "Payment.ProviderResultUnknown";
    public const string PaymentNotFoundErrorCode = "Payment.NotFound";
    public const string WebhookSignatureInvalidErrorCode = "Payment.WebhookSignatureInvalid";
    public const string WebhookPayloadInvalidErrorCode = "Payment.WebhookPayloadInvalid";
    public const string PaymentConcurrentUpdateErrorCode = "Payment.ConcurrentUpdate";
    public const string PaymentAmountOutOfRangeErrorCode = "Payment.AmountOutOfRange";

    /// <summary>The price is storable, but converted to the accounting currency it is too large to store; reported against <c>price</c>.</summary>
    public static Error PaymentAmountOutOfRange(decimal amountTarget, string targetCurrency)
    {
        return Error.Validation(
            PaymentAmountOutOfRangeErrorCode,
            $"The price converted to {targetCurrency} ({amountTarget} {targetCurrency}) exceeds the largest amount that can be stored ({PaymentAccounting.MaxStoredAmount} {targetCurrency}).",
            new Dictionary<string, object> { [ErrorExtensions.PropertyNameMetadataKey] = nameof(Bookings.PayForBooking.PayForBookingCommand.Price) }
        );
    }

    public static Error PaymentInProgress(Guid bookingId)
    {
        return Error.Conflict(PaymentInProgressErrorCode, $"Booking '{bookingId}' already has a payment attempt waiting for the provider result.");
    }
    public static Error PaymentProviderUnavailable(string detail)
    {
        return Error.Failure(PaymentProviderUnavailableErrorCode, $"The payment provider did not accept the payment: {detail}");
    }
    /// <summary>
    /// The provider did not answer in time, so it may or may not have registered the payment. The attempt stays pending,
    /// and the next pay request for the booking resumes it with the same idempotency key.
    /// </summary>
    public static Error PaymentProviderTimeout()
    {
        return Error.Failure(
            PaymentProviderTimeoutErrorCode,
            "The payment provider did not answer in time. Repeat the payment request to resume the same payment."
        );
    }
    /// <summary>
    /// The request may have reached the provider, but no clear answer came back: the connection broke, the provider failed with a
    /// server error, or its answer had no payment id. Like a timeout, the attempt stays pending and the next pay request for the
    /// booking resumes it with the same idempotency key, so a payment the provider did accept is not started twice.
    /// </summary>
    public static Error PaymentProviderResultUnknown(string detail)
    {
        return Error.Failure(
            PaymentProviderResultUnknownErrorCode,
            $"The result of the payment at the provider is unknown ({detail}). Repeat the payment request to resume the same payment."
        );
    }

    /// <summary>
    /// Whether <paramref name="error"/> from the provider leaves the payment's fate unknown, so the attempt must stay pending and be
    /// resumed with the same idempotency key, instead of being marked failed.
    /// </summary>
    public static bool IsProviderResultUnknown(Error error)
    {
        return error.Code is PaymentProviderTimeoutErrorCode or PaymentProviderResultUnknownErrorCode;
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
