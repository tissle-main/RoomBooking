using Microsoft.AspNetCore.Identity;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;

namespace RoomBooking.WebAPI.Features.Auth;

public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// Users, roles and their stores with the application's account rules. The Web API adds sign-in and token providers on top;
    /// tests use it as it is to run <see cref="Services.AccountantAccountSeeder"/> with the same password rules.
    /// </summary>
    public static IdentityBuilder AddRoomBookingIdentity(this IServiceCollection services)
    {
        return services.AddIdentityCore<UserEntity>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequiredLength = AuthConstraints.PasswordMinLength;
        }).AddRoles<RoleEntity>().AddEntityFrameworkStores<AppDbContext>();
    }
}
