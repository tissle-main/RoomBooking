using ErrorOr;

namespace RoomBooking.WebAPI.Features.Payment.Services;

public interface IPaymentService
{
    /// <summary>
    /// Registers a payment with the provider. The final result arrives later through the webhook.
    /// </summary>
    public abstract ValueTask<ErrorOr<PaymentInitiation>> CreatePaymentAsync(
        Guid attemptId,
        decimal amount,
        string currency,
        CancellationToken cancellationToken
    );
}
