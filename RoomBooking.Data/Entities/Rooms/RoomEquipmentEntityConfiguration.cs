using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Rooms;

public sealed class RoomEquipmentEntityConfiguration : IEntityTypeConfiguration<RoomEquipmentEntity>
{
    #region IEntityTypeConfiguration<RoomEquipmentEntity>
    public void Configure(EntityTypeBuilder<RoomEquipmentEntity> builder)
    {
        builder.ToTable("RoomEquipment");
        builder.HasKey(e => new { e.RoomId, e.Code });
        //Stored by name, so the table reads the same as the API and a reordered enum does not change the data.
        builder.Property(e => e.Code).HasConversion<string>().HasMaxLength(RoomEntityConstaints.EquipmentCodeMaxLength);
        builder.HasOne(e => e.Room).WithMany(r => r.Equipment).HasForeignKey(e => e.RoomId).IsRequired().OnDelete(DeleteBehavior.Cascade);
    }
    #endregion
}
