using Meilisearch;
using RoomBooking.WebAPI.Features.Search.Services;

namespace RoomBooking.UnitTests.Features.Search;

public sealed class RoomSearchIndexTests
{
    [Test]
    public async ValueTask HasExpectedSettings_ShouldBeTrue_ForTheIndexSettings()
    {
        //Arrange: the order of attributes does not matter.
        Settings live = new()
        {
            SearchableAttributes = ["name"],
            FilterableAttributes = ["isFree", "equipment", "capacity"]
        };

        //Act, Assert
        await Assert.That(RoomSearchIndex.HasExpectedSettings(live)).IsTrue();
        await Assert.That(RoomSearchIndex.HasExpectedSettings(RoomSearchIndex.Settings)).IsTrue();
    }

    /// <summary>An index built before rooms could be filtered by <c>isFree</c> is rebuilt at startup.</summary>
    [Test]
    public async ValueTask HasExpectedSettings_ShouldBeFalse_WhenIsFreeIsNotFilterable()
    {
        //Arrange
        Settings live = new() { SearchableAttributes = ["name"], FilterableAttributes = ["capacity", "equipment"] };

        //Act, Assert
        await Assert.That(RoomSearchIndex.HasExpectedSettings(live)).IsFalse();
    }

    [Test]
    public async ValueTask HasExpectedSettings_ShouldBeFalse_WhenSearchableAttributesDiffer()
    {
        //Arrange: a new index searches every attribute ("*").
        Settings live = new() { SearchableAttributes = ["*"], FilterableAttributes = ["capacity", "equipment", "isFree"] };

        //Act, Assert
        await Assert.That(RoomSearchIndex.HasExpectedSettings(live)).IsFalse();
    }

    [Test]
    public async ValueTask IsUnavailable_ShouldBeTrue_WhenFilterIsRejectedByOutdatedIndex()
    {
        //Arrange
        MeilisearchApiError error = new(new MeilisearchApiErrorContent("Attribute `isFree` is not filterable.", RoomSearchIndex.InvalidSearchFilterCode, "invalid_request", ""));

        //Act, Assert
        await Assert.That(RoomSearchIndex.IsUnavailable(error, CancellationToken.None)).IsTrue();
    }
}
