using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;

namespace RoomBooking.IntegrationTests.Features.Rooms;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class RoomSeedingTests(AppFixture thisApp)
{
    /// <summary>
    /// Rooms are cleared between tests, so the startup seed is checked by restarting the Web API on an empty database.
    /// </summary>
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
}
