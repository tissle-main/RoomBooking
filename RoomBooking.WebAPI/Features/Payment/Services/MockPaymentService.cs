using ErrorOr;
using Mediator;

namespace RoomBooking.WebAPI.Features.Payment.Services;

public sealed class MockPaymentService : IPaymentService
{
    #region IPaymentService
    public ValueTask<ErrorOr<Unit>> PayAsync(decimal price, string currency, CancellationToken cancellationToken)
    {
        if(currency == "XXX")
        {
            return ValueTask.FromResult<ErrorOr<Unit>>(Error.Failure("Payment.Declined", "The payment was declined."));
        }
        return ValueTask.FromResult(Unit.Value.ToErrorOr());
    }
    #endregion
}