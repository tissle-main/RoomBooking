using FluentValidation;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Bookings.PayForBooking;

public sealed class PayForBookingCommandValidator : AbstractValidator<PayForBookingCommand>
{
    public PayForBookingCommandValidator()
    {
        base.RuleFor(c => c.Price).GreaterThanOrEqualTo(0m);
        base.RuleFor(c => c.Currency).NotEmpty().Length(PaymentEntityConstraints.CurrencyMaxLength);
    }
}
