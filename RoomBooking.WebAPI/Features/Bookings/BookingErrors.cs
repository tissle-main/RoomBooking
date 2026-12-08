using ErrorOr;

namespace RoomBooking.WebAPI.Features.Bookings;

public static class BookingErrors
{
    public const string BookingNotFoundErrorCode = "Booking.NotFound";
    public const string BookingOverlapsErrorCode = "Booking.Overlaps";
    public const string BookingRoomBusyErrorCode = "Booking.RoomBusy";
    public const string BookingAccessDeniedErrorCode = "Booking.AccessDenied";
    public const string BookingCannotBePaidErrorCode = "Booking.CannotBePaid";
    public const string BookingSlotTakenErrorCode = "Booking.SlotTaken";
    public const string BookingCannotBeCancelledErrorCode = "Booking.CannotBeCancelled";
    public const string BookingCannotBeDownloadedErrorCode = "Booking.CannotBeDownloaded";
    public const string BookingUserEmailMissingErrorCode = "Booking.UserEmailMissing";
    public const string BookingRoomMissingErrorCode = "Booking.RoomMissing";
    public const string BookingRoomUnderMaintenanceErrorCode = "Booking.RoomUnderMaintenance";

    public static Error BookingNotFound(Guid bookingId)
    {
        return Error.NotFound(BookingNotFoundErrorCode, $"Booking with id '{bookingId}' not found.");
    }
    public static Error BookingOverlaps()
    {
        return Error.Conflict(BookingOverlapsErrorCode, "The room is already booked during the requested time period.");
    }
    public static Error BookingRoomBusy(Guid roomId)
    {
        return Error.Conflict(BookingRoomBusyErrorCode, $"Room '{roomId}' is busy with other booking requests. Try again later.");
    }
    public static Error BookingAccessDenied(Guid bookingId)
    {
        return Error.Forbidden(BookingAccessDeniedErrorCode, $"User does not have access to booking '{bookingId}'.");
    }
    public static Error BookingCannotBePaid(Guid bookingId)
    {
        return Error.Conflict(BookingCannotBePaidErrorCode, $"Booking '{bookingId}' is cancelled, expired, already paid, or does not require payment.");
    }
    public static Error BookingSlotTaken(Guid bookingId)
    {
        return Error.Conflict(BookingSlotTakenErrorCode, $"The period of booking '{bookingId}' has been taken by another booking after its payment failed.");
    }
    public static Error BookingCannotBeCancelled(Guid bookingId)
    {
        return Error.Conflict(BookingCannotBeCancelledErrorCode, $"Booking '{bookingId}' has expired and cannot be cancelled.");
    }
    public static Error BookingCannotBeDownloaded(Guid bookingId)
    {
        return Error.Conflict(BookingCannotBeDownloadedErrorCode, $"Booking '{bookingId}' is cancelled or is not paid.");
    }
    public static Error BookingUserEmailMissing(Guid userId)
    {
        return Error.Failure(BookingUserEmailMissingErrorCode, $"User '{userId}' does not have an email address.");
    }
    public static Error BookingRoomMissing(Guid roomId, Guid bookingId)
    {
        return Error.Failure(BookingRoomMissingErrorCode, $"Room '{roomId}' was not found for booking '{bookingId}'.");
    }
    public static Error BookingRoomUnderMaintenance(Guid roomId)
    {
        return Error.Conflict(BookingRoomUnderMaintenanceErrorCode, $"Room '{roomId}' is closed for maintenance during the requested time period.");
    }
}