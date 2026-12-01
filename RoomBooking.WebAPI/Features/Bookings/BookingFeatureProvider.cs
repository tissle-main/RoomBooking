using RoomBooking.WebAPI.Features.Bookings.CancelBooking;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.DownloadBookingCalendar;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Bookings.Services;

namespace RoomBooking.WebAPI.Features.Bookings;

public sealed class BookingFeatureProvider : FeatureProvider
{
    #region Base
    public override void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IBookingCalendarService, BookingCalendarService>();
    }
    public override void MapEndpoints(WebApplication app)
    {
        app.MapGetActiveBookingsEndpoint();
        app.MapCreateBookingEndpoint();
        app.MapCancelBookingEndpoint();
        app.MapPayForBookingEndpoint();
        app.MapDownloadBookingCalendarEndpoint();
    }
    #endregion
}