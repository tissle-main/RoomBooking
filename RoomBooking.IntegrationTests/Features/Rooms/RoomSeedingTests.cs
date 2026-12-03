using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.IntegrationTests.Seeders;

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
    public async ValueTask WebApiStartup_ShouldKeepExistingRooms_WhenDatabaseHasRooms(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RoomEntity existingRoom = await thisApp.AddRoomAsync(isFree: false, cancellationToken);

        //Act
        await thisApp.RestartWebApiAsync(cancellationToken);

        //Assert
        Guid[] roomIds = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Rooms.Select(room => room.Id).ToArrayAsync(cancellationToken));
        await Assert.That(roomIds).IsEquivalentTo([existingRoom.Id]);
    }
}
