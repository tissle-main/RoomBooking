namespace RoomBooking.WebAPI.Features.Auth.Options;

/// <summary>The administrator account the Web API creates at startup, with the <c>Admin</c> role.</summary>
public sealed class AdminAccountOptions : RoleAccountOptions
{
    public const string SectionName = "Admin";
}
