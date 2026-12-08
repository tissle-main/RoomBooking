using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Search.Services;

namespace RoomBooking.UnitTests.Features.Search;

public sealed class RoomSearchFilterTests
{
    [Test]
    public async ValueTask Build_ShouldRequireCapacityAndEveryCode()
    {
        //Act
        string? filter = RoomSearchFilter.Build(8, [RoomEquipmentCode.Screen, RoomEquipmentCode.Camera]);

        //Assert
        await Assert.That(filter).IsEqualTo("capacity >= 8 AND equipment = \"Camera\" AND equipment = \"Screen\"");
    }

    [Test]
    public async ValueTask Build_ShouldListEachCodeOnce()
    {
        //Act
        string? filter = RoomSearchFilter.Build(null, [RoomEquipmentCode.Camera, RoomEquipmentCode.Camera]);

        //Assert
        await Assert.That(filter).IsEqualTo("equipment = \"Camera\"");
    }

    [Test]
    public async ValueTask Build_ShouldFilterByCapacityOnly_WhenNoEquipmentIsRequired()
    {
        //Act
        string? filter = RoomSearchFilter.Build(12, []);

        //Assert
        await Assert.That(filter).IsEqualTo("capacity >= 12");
    }

    [Test]
    public async ValueTask Build_ShouldReturnNull_WhenThereIsNothingToFilterBy()
    {
        //Act
        string? filter = RoomSearchFilter.Build(null, []);

        //Assert
        await Assert.That(filter).IsNull();
    }
}
