using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.EmailOutbox;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Email.Services;

public interface ISupportEmailFactory
{
    /// <summary>Creates the support notification for a payment that succeeded after the booking hold expired.</summary>
    EmailOutboxEntity CreateLatePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient);

    /// <summary>Creates the support notification for a payment that succeeded after another booking took the booking's period.</summary>
    EmailOutboxEntity CreateSlotTakenPayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient);

    /// <summary>Creates the support notification for a payment that succeeded for a period the room is closed for maintenance.</summary>
    EmailOutboxEntity CreateMaintenancePayment(BookingEntity booking, PaymentAttemptEntity attempt, DateTime receivedAtUtc, string recipient);
}
