using FluentValidation;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingCommandValidator : AbstractValidator<PayForBookingCommand>
{
    public PayForBookingCommandValidator()
    {
        base.RuleFor(c => c.Price).GreaterThanOrEqualTo(0m);
        //An ISO 4217 code in upper case, such as USD or UAH; whether a rate exists for it is checked by the rate provider.
        base.RuleFor(c => c.Currency).NotEmpty().Length(PaymentEntityConstraints.CurrencyMaxLength).Matches("^[A-Z]{3}$");
    }
}
