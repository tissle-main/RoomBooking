using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Rooms;

namespace RoomBooking.IntegrationTests.Features.Rooms;

/// <summary>
/// Rooms are cleared between tests, so the startup seed is checked by restarting the Web API.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class RoomSeedingTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask WebApiStartup_ShouldSeedFreeAndPaidRooms_WhenDatabaseHasNoRooms(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        await thisApp.RestartWebApiAsync(cancellationToken);

        //Assert
        RoomEntity[] rooms = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Rooms.AsNoTracking().ToArrayAsync(cancellationToken));
        await Assert.That(rooms.Length).IsGreaterThanOrEqualTo(2);
        await Assert.That(rooms.Any(room => room.IsFree)).IsTrue();
        await Assert.That(rooms.Any(room => !room.IsFree)).IsTrue();
    }

    [Test]
    public async ValueTask WebApiStartup_ShouldKeepExistingRoomsAndAddDemoRooms_WhenDatabaseHasRooms(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RoomEntity existingRoom = await thisApp.AddRoomAsync(isFree: false, cancellationToken);

        //Act
        await thisApp.RestartWebApiAsync(cancellationToken);

        //Assert
        string[] roomNames = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Rooms.Select(room => room.Name).ToArrayAsync(cancellationToken));
        string[] expected = [existingRoom.Name, .. RoomDemoData.CreateRooms().Select(room => room.Name)];
        await Assert.That(roomNames).IsEquivalentTo(expected);
    }

    [Test]
    public async ValueTask WebApiStartup_ShouldNotDuplicateOrChangeDemoRooms_WhenTheyExist(CancellationToken cancellationToken)
    {
        //Arrange: a demo room someone has changed since it was seeded.
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddRoomAsync(isFree: false, cancellationToken, name: "Орбіта", capacity: 3);

        //Act
        await thisApp.RestartWebApiAsync(cancellationToken);
        await thisApp.RestartWebApiAsync(cancellationToken);

        //Assert
        RoomEntity[] rooms = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Rooms.AsNoTracking().Include(room => room.Equipment).ToArrayAsync(cancellationToken));
        await Assert.That(rooms.Length).IsEqualTo(RoomDemoData.CreateRooms().Count);
        RoomEntity orbita = rooms.Single(room => room.Name == "Орбіта");
        await Assert.That(orbita.Capacity).IsEqualTo(3);
        await Assert.That(orbita.Equipment).IsEmpty();
        RoomEntity kometa = rooms.Single(room => room.Name == "Комета");
        await Assert.That(kometa.Capacity).IsEqualTo(6);
        await Assert.That(kometa.Equipment.Select(item => item.Code)).IsEquivalentTo([RoomEquipmentCode.Camera, RoomEquipmentCode.Screen]);
    }
}
