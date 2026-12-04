using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Roles;

/// <summary>
/// Seeds the application's roles with a migration, so every database has them with the same ids. The id and concurrency stamp
/// are fixed: generated values would make EF see a model change on every build.
/// </summary>
public sealed class RoleEntityConfiguration : IEntityTypeConfiguration<RoleEntity>
{
    public static Guid AccountantRoleId { get; } = Guid.Parse("70c9a82a-7e54-4222-a7ac-38de6fca92b4");

    #region IEntityTypeConfiguration<RoleEntity>
    public void Configure(EntityTypeBuilder<RoleEntity> builder)
    {
        builder.HasData(new RoleEntity
        {
            Id = AccountantRoleId,
            Name = RoleNames.Accountant,
            NormalizedName = RoleNames.Accountant.ToUpperInvariant(),
            ConcurrencyStamp = "70c9a82a-7e54-4222-a7ac-38de6fca92b4"
        });
    }
    #endregion
}
