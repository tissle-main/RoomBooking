using Facet;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

[Facet(
    sourceType: typeof(BookingEntity),
    exclude: [
        nameof(BookingEntity.Id),
        nameof(BookingEntity.Title),
        nameof(BookingEntity.Cancelled),
        nameof(BookingEntity.PaymentState),
        nameof(BookingEntity.PendingPaymentExpireAt),
        nameof(BookingEntity.PaymentTime),
        nameof(BookingEntity.RoomId),
        nameof(BookingEntity.UserId),
        nameof(BookingEntity.Room),
        nameof(BookingEntity.User),
        nameof(BookingEntity.PaymentAttempts)
    ]
)]
public sealed partial class BookingPeriodDto : IBookingDto;
