using Facet;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

[Facet(
    sourceType: typeof(BookingEntity),
    exclude: [
        nameof(BookingEntity.Room),
        nameof(BookingEntity.User),
        nameof(BookingEntity.PaymentState),
        nameof(BookingEntity.PendingPaymentExpireAt),
        nameof(BookingEntity.PaymentTime)
    ]
)]
public sealed partial class BookingDto : IBookingDto;