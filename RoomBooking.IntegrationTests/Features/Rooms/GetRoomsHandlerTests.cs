using RoomBooking.Testing;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Rooms.GetRooms;

namespace RoomBooking.IntegrationTests.Features.Rooms;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class GetRoomsHandlerTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Handler_ShouldReturnAllRooms(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        RoomEntity[] addedRooms =
        [
            await thisApp.AddRoomAsync(isFree: true, cancellationToken),
            await thisApp.AddRoomAsync(isFree: false, cancellationToken),
            await thisApp.AddRoomAsync(isFree: false, cancellationToken, capacity: 10, equipment: [RoomEquipmentCode.Screen, RoomEquipmentCode.Camera])
        ];

        //Act
        RoomDto[]? rooms = await thisApp.HttpClient.GetRoomsAsync(cancellationToken);

        //Assert
        await Assert.That(rooms).IsNotNull();
        RoomDto[] expectedRooms = addedRooms.Select(RoomDto.Projection.Compile()).ToArray();
        await Assert.That(rooms!.Select(Describe)).IsEquivalentTo(expectedRooms.Select(Describe));
    }

    /// <summary>A value to compare rooms by: the DTO compares its equipment list by reference.</summary>
    private static string Describe(RoomDto room)
    {
        return $"{room.Id} {room.Name} {room.IsFree} {room.Capacity} [{string.Join(",", room.Equipment)}]";
    }
}
