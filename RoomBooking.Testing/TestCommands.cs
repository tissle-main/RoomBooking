using RoomBooking.Data.Entities.Bookings;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;
using RoomBooking.WebAPI.Features.Bookings.CreateBooking;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;

namespace RoomBooking.Testing;

/// <summary>Valid commands with fixed values. Tests change the one value they check with a <c>with</c> expression.</summary>
public static class TestCommands
{
    public const decimal Price = 100m;
    public const string Currency = "UAH";

    public static RegisterUserCommand RegisterUser(string? email = null, string password = TestUsers.ValidPassword)
    {
        return new RegisterUserCommand(email ?? TestUsers.UniqueEmail(), password);
    }

    public static LoginUserCommand LoginUser(string? email = null, string password = TestUsers.ValidPassword)
    {
        return new LoginUserCommand(email ?? TestUsers.UniqueEmail(), password);
    }

    public static CreateBookingCommand CreateBooking(
        Guid roomId,
        DateTimeOffset? start = null,
        DateTimeOffset? end = null,
        string title = TestBookings.Title
    )
    {
        return new CreateBookingCommand(new BookingEntity()
        {
            Title = title,
            StartTime = start ?? TestBookings.DefaultStart,
            EndTime = end ?? TestBookings.DefaultEnd,
            RoomId = roomId
        });
    }

    public static PayForBookingCommand PayForBooking(Guid? bookingId = null)
    {
        return new PayForBookingCommand(bookingId ?? Guid.NewGuid(), Price, Currency);
    }
}
