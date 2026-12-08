namespace RoomBooking.WebAPI.Features.Auth.Options;

/// <summary>The accountant account the Web API creates at startup, with the <c>Accountant</c> role.</summary>
public sealed class AccountantAccountOptions : RoleAccountOptions
{
    public const string SectionName = "Accountant";
}
