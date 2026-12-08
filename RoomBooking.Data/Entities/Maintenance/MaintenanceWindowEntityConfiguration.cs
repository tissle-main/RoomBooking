using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Maintenance;

public sealed class MaintenanceWindowEntityConfiguration : IEntityTypeConfiguration<MaintenanceWindowEntity>
{
    #region IEntityTypeConfiguration<MaintenanceWindowEntity>
    public void Configure(EntityTypeBuilder<MaintenanceWindowEntity> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.ExternalId).IsRequired().HasMaxLength(MaintenanceWindowEntityConstraints.ExternalIdMaxLength);
        builder.Property(m => m.StartTime).IsRequired();
        builder.Property(m => m.EndTime).IsRequired();
        builder.Property(m => m.ImportedAt).IsRequired();
        //Configured from this side only: a room does not list its maintenance windows.
        builder.HasOne(m => m.Room).WithMany().HasForeignKey(m => m.RoomId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(m => m.ExternalId).IsUnique();
        //The overlap check of a booking looks up the windows of one room around a period.
        builder.HasIndex(m => new { m.RoomId, m.StartTime, m.EndTime });
    }
    #endregion
}
