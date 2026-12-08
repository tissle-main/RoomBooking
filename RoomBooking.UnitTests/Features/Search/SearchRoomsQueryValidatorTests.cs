using FluentValidation.TestHelper;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.WebAPI.Features.Search.SearchRooms;

namespace RoomBooking.UnitTests.Features.Search;

public sealed class SearchRoomsQueryValidatorTests
{
    public SearchRoomsQueryValidator Validator { get; } = new();

    [Test]
    [Arguments(null, null)]
    [Arguments("Орбта", 1)]
    [Arguments("", 8)]
    public async ValueTask Validator_ShouldPass_WhenQueryIsValid(string? name, int? minCapacity, CancellationToken cancellationToken)
    {
        //Arrange
        SearchRoomsQuery query = new(name, minCapacity, ["Camera", "screen", "WHITEBOARD"]);

        //Act
        TestValidationResult<SearchRoomsQuery> result = await Validator.TestValidateAsync(query, null, cancellationToken);

        //Assert
        result.ShouldNotHaveAnyValidationErrors();
        await Assert.That(query.EquipmentCodes).IsEquivalentTo([RoomEquipmentCode.Camera, RoomEquipmentCode.Screen, RoomEquipmentCode.Whiteboard]);
    }

    [Test]
    [Arguments(0)]
    [Arguments(-3)]
    public async ValueTask Validator_ShouldNotPass_WhenMinCapacityIsBelowOne(int minCapacity, CancellationToken cancellationToken)
    {
        //Act
        TestValidationResult<SearchRoomsQuery> result = await Validator.TestValidateAsync(new SearchRoomsQuery(null, minCapacity, null), null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(q => q.MinCapacity);
    }

    [Test]
    [Arguments("Projector")]
    [Arguments("0")] //Enum.TryParse would accept a number
    [Arguments("")]
    public async ValueTask Validator_ShouldNotPass_WhenEquipmentCodeIsUnknown(string code, CancellationToken cancellationToken)
    {
        //Act
        TestValidationResult<SearchRoomsQuery> result = await Validator.TestValidateAsync(new SearchRoomsQuery(null, null, ["Camera", code]), null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor("Equipment[1]").WithErrorCode(SearchRoomsQueryValidator.UnknownEquipmentErrorCode);
    }

    [Test]
    public async ValueTask Validator_ShouldNotPass_WhenNameQueryIsTooLong(CancellationToken cancellationToken)
    {
        //Act
        SearchRoomsQuery query = new(new string('a', RoomEntityConstaints.NameMaxLength + 1), null, null);
        TestValidationResult<SearchRoomsQuery> result = await Validator.TestValidateAsync(query, null, cancellationToken);

        //Assert
        result.ShouldHaveValidationErrorFor(q => q.Name);
    }
}
