namespace RoomBooking.WebAPI.Features.Auth;

/// <summary>Named authorization policies, registered in <see cref="AuthFeatureProvider"/>.</summary>
public static class AuthPolicies
{
    /// <summary>A signed-in user with the <c>Accountant</c> role. Others get <c>403</c>, anonymous requests <c>401</c>.</summary>
    public const string Accountant = "Accountant";

    /// <summary>A signed-in user with the <c>Admin</c> role. Others get <c>403</c>, anonymous requests <c>401</c>.</summary>
    public const string Admin = "Admin";
}
