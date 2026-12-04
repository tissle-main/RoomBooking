using FluentValidation;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.WebAPI.Features.Payment;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingCommandValidator : AbstractValidator<PayForBookingCommand>
{
    public PayForBookingCommandValidator()
    {
        //Checked before the conversion and the provider call: the amount sent to the provider is the one stored (decimal(18,2)),
        //so the provider and accounting never see two different amounts for one payment. Trailing zeros do not count (100.50 = 100.5).
        base.RuleFor(c => c.Price)
            .GreaterThanOrEqualTo(PaymentAccounting.MinAmount)
            .PrecisionScale(PaymentEntityConstraints.AmountPrecision, PaymentEntityConstraints.AmountScale, ignoreTrailingZeros: true);
        //An ISO 4217 code in upper case, such as USD or UAH; whether a rate exists for it is checked by the rate provider.
        base.RuleFor(c => c.Currency).NotEmpty().Length(PaymentEntityConstraints.CurrencyMaxLength).Matches("^[A-Z]{3}$");
    }
}
