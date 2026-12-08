namespace RoomBooking.Data.Entities.Roles;

/// <summary>The roles the application knows. Each is created by a migration (see <see cref="RoleEntityConfiguration"/>).</summary>
public static class RoleNames
{
    /// <summary>Reads accounting data, such as the export of successful payments.</summary>
    public const string Accountant = "Accountant";

    /// <summary>Runs maintenance operations of the application, such as rebuilding the room search index.</summary>
    public const string Admin = "Admin";
}
