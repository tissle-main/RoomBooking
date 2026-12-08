using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Options;

namespace RoomBooking.WebAPI.Features.Auth.Services;

/// <summary>Creates the configured administrator account with the <see cref="RoleNames.Admin"/> role at startup.</summary>
public sealed class AdminAccountSeeder(
    AppDbContext thisDbContext,
    UserManager<UserEntity> thisUserManager,
    IOptions<AdminAccountOptions> thisOptions,
    ILogger<AdminAccountSeeder> thisLogger
) : RoleAccountSeeder<AdminAccountOptions>(thisDbContext, thisUserManager, thisOptions, thisLogger)
{
    protected override string RoleName => RoleNames.Admin;
    protected override string SectionName => AdminAccountOptions.SectionName;
    protected override string AccountKind => "administrator";
}
