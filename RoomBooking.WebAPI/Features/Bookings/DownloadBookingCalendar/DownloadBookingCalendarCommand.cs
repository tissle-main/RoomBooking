using ErrorOr;
using Mediator;
using RoomBooking.WebAPI.Behaviors.Authorized;

namespace RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;

public sealed record class DownloadBookingCalendarCommand(Guid BookingId) : ICommand<ErrorOr<string>>, IAuthorizedBehaviorMessage;
