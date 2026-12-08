using System.Text.Json.Serialization;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

[JsonPolymorphic]
[JsonDerivedType(typeof(BookingDto), "booking")]
[JsonDerivedType(typeof(BookingPeriodDto), "bookingPeriod")]
[JsonDerivedType(typeof(MaintenancePeriodDto), "maintenancePeriod")]
public interface IBookingDto
{
    DateTimeOffset StartTime { get; }
    DateTimeOffset EndTime { get; }
}
