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
    [Arguments(true, "capacity >= 8 AND equipment = \"Camera\" AND equipment = \"Screen\" AND isFree = true")]
    [Arguments(false, "capacity >= 8 AND equipment = \"Camera\" AND equipment = \"Screen\" AND isFree = false")]
    [Arguments(null, "capacity >= 8 AND equipment = \"Camera\" AND equipment = \"Screen\"")]
    public async ValueTask Build_ShouldAddIsFree_WhenGiven(bool? isFree, string expected)
    {
        //Act
        string? filter = RoomSearchFilter.Build(8, [RoomEquipmentCode.Camera, RoomEquipmentCode.Screen], isFree);

        //Assert
        await Assert.That(filter).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async ValueTask Build_ShouldFilterByIsFreeOnly_WhenNothingElseIsGiven(bool isFree)
    {
        //Act
        string? filter = RoomSearchFilter.Build(null, [], isFree);

        //Assert
        await Assert.That(filter).IsEqualTo($"isFree = {(isFree ? "true" : "false")}");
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
