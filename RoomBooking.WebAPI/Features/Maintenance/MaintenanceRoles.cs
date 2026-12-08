namespace RoomBooking.WebAPI.Features.Maintenance;

/// <summary>Who may run the maintenance operations.</summary>
public static class MaintenanceRoles
{
    //TODO(RB-11): use RoleNames.Admin once the Admin role and its migration are merged; until then the role is referenced by name only.
    /// <summary>The application administrator role.</summary>
    public const string Admin = "Admin";
}
