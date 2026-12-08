using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>
/// Rooms are cleared by <see cref="AppFixture.ResetAsync"/> like any other table,
/// so every test adds the rooms it needs instead of relying on the Web API's startup seed.
/// </summary>
public static class RoomSeeder
{
    public static async ValueTask<RoomEntity> AddRoomAsync(
        this AppFixture app,
        bool isFree,
        CancellationToken cancellationToken,
        string? name = null,
        int capacity = RoomEntityConstaints.DefaultCapacity,
        params RoomEquipmentCode[] equipment
    )
    {
        RoomEntity room = new()
        {
            Name = name ?? $"Room {Guid.NewGuid():N}",
            IsFree = isFree,
            Capacity = capacity
        };
        room.Equipment.AddRange(equipment.Select(code => new RoomEquipmentEntity { RoomId = room.Id, Code = code }));
        await app.ExecuteDbContextAsync(async db =>
        {
            await db.Rooms.AddAsync(room, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });
        return room;
    }
}
