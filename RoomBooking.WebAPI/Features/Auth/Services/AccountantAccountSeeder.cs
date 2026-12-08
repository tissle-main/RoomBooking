using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Options;

namespace RoomBooking.WebAPI.Features.Auth.Services;

/// <summary>Creates the configured accountant account with the <see cref="RoleNames.Accountant"/> role at startup.</summary>
public sealed class AccountantAccountSeeder(
    AppDbContext thisDbContext,
    UserManager<UserEntity> thisUserManager,
    IOptions<AccountantAccountOptions> thisOptions,
    ILogger<AccountantAccountSeeder> thisLogger
) : RoleAccountSeeder<AccountantAccountOptions>(thisDbContext, thisUserManager, thisOptions, thisLogger)
{
    protected override string RoleName => RoleNames.Accountant;
    protected override string SectionName => AccountantAccountOptions.SectionName;
    protected override string AccountKind => "accountant";
}
