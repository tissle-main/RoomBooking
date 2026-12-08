using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Rooms;

public sealed class RoomEntityConfiguration : IEntityTypeConfiguration<RoomEntity>
{
    #region IEntityTypeConfiguration<RoomEntity>
    public void Configure(EntityTypeBuilder<RoomEntity> builder)
    {
        builder.ToTable(table => table.HasCheckConstraint("CK_Rooms_Capacity", $"[Capacity] >= {RoomEntityConstaints.CapacityMin}"));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Name).IsRequired().HasMaxLength(RoomEntityConstaints.NameMaxLength);
        builder.Property(r => r.IsFree).IsRequired();
        builder.Property(r => r.Capacity).IsRequired();
    }
    #endregion
}
