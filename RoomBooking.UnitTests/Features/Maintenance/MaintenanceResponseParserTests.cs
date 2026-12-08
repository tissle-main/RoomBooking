using ErrorOr;
using RoomBooking.WebAPI.Features.Maintenance;
using RoomBooking.WebAPI.Features.Maintenance.Services;

namespace RoomBooking.UnitTests.Features.Maintenance;

public sealed class MaintenanceResponseParserTests
{
    private const string RoomId = "0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11";
    private const string OtherRoomId = "6a3b7f12-8c4d-4e5f-9a0b-1c2d3e4f5a6b";

    private static string Window(string externalId = "FAC-1", string roomId = RoomId, string start = "\"2030-01-01T10:00:00Z\"", string end = "\"2030-01-01T11:00:00Z\"")
    {
        return $"{{\"externalId\": \"{externalId}\", \"roomId\": \"{roomId}\", \"start\": {start}, \"end\": {end}}}";
    }

    [Test]
    public async ValueTask Parse_ShouldReadEveryWindow()
    {
        //Arrange
        string json = $"[{Window()}, {Window("FAC-2", OtherRoomId, "\"2030-01-02T08:30:00.000+00:00\"", "\"2030-01-02T09:00:00Z\"")}]";

        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Value).IsEquivalentTo(new MaintenanceWindowData[]
        {
            new("FAC-1", Guid.Parse(RoomId), new DateTimeOffset(2030, 1, 1, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 11, 0, 0, TimeSpan.Zero)),
            new("FAC-2", Guid.Parse(OtherRoomId), new DateTimeOffset(2030, 1, 2, 8, 30, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 2, 9, 0, 0, TimeSpan.Zero))
        });
    }

    [Test]
    public async ValueTask Parse_ShouldAcceptAnEmptyList_AndIgnoreUnknownProperties()
    {
        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> empty = MaintenanceResponseParser.Parse("[]");
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> extra = MaintenanceResponseParser.Parse(
            $"[{{\"externalId\": \"FAC-1\", \"roomId\": \"{RoomId}\", \"start\": \"2030-01-01T10:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\", \"comment\": \"Ремонт\"}}]"
        );

        //Assert
        await Assert.That(empty.IsError).IsFalse();
        await Assert.That(empty.Value).IsEmpty();
        await Assert.That(extra.IsError).IsFalse();
        await Assert.That(extra.Value.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments("", "not JSON")]
    [Arguments("not json", "not JSON")]
    [Arguments("{\"windows\": []}", "not an array")]
    [Arguments("[1]", "not a window object")]
    [Arguments("[{\"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T10:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].externalId is missing")]
    [Arguments("[{\"externalId\": \" \", \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T10:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].externalId is empty")]
    [Arguments("[{\"externalId\": 5, \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T10:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].externalId is a JSON Number")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"room-1\", \"start\": \"2030-01-01T10:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].roomId 'room-1' is not a room id")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].start is missing")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": null, \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].start is missing")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": \"tomorrow\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].start 'tomorrow' is not an ISO 8601 time")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T10:00:00\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].start '2030-01-01T10:00:00' is not an ISO 8601 time with an offset")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T10:00:00+02:00\", \"end\": \"2030-01-01T11:00:00Z\"}]", "is not in UTC")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T11:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].end is not later than start")]
    [Arguments("[{\"externalId\": \"FAC-1\", \"roomId\": \"" + RoomId + "\", \"start\": \"2030-01-01T12:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]", "[0].end is not later than start")]
    public async ValueTask Parse_ShouldRejectTheWholeList_WhenAnswerIsInvalid(string json, string expectedProblem)
    {
        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Errors.All(error => error.Code == MaintenanceErrors.SourceResponseInvalidErrorCode)).IsTrue();
        await Assert.That(result.Errors.Any(error => error.Description.Contains(expectedProblem, StringComparison.Ordinal)))
            .IsTrue().Because(string.Join(" | ", result.Errors.Select(error => error.Description)));
    }

    [Test]
    public async ValueTask Parse_ShouldRejectTheWholeList_WhenOneWindowOfManyIsInvalid()
    {
        //Arrange
        string json = $"[{Window()}, {Window("FAC-2", end: "\"2030-01-01T09:00:00Z\"")}, {Window("FAC-3")}]";

        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Errors.Select(error => error.Description).Single()).Contains("[1].end is not later than start");
    }

    [Test]
    [Arguments("FAC-1", "FAC-1")]
    [Arguments("FAC-1", "fac-1")]
    public async ValueTask Parse_ShouldRejectRepeatedExternalIds(string first, string second)
    {
        //Arrange
        string json = $"[{Window(first)}, {Window(second, start: "\"2030-01-02T10:00:00Z\"", end: "\"2030-01-02T11:00:00Z\"")}]";

        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.FirstError.Description).Contains($"[1].externalId '{second}' repeats the id of [0]");
    }

    [Test]
    public async ValueTask Parse_ShouldRejectExternalIdsLongerThanTheColumn()
    {
        //Arrange
        string json = $"[{Window(new string('x', 201))}]";

        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.FirstError.Description).Contains("longer than 200 characters");
    }

    [Test]
    public async ValueTask Parse_ShouldReportAtMostTheLimit_AndTheyShouldMapTo502()
    {
        //Arrange
        string json = "[" + string.Join(", ", Enumerable.Repeat("1", 50)) + "]";

        //Act
        ErrorOr<IReadOnlyList<MaintenanceWindowData>> result = MaintenanceResponseParser.Parse(json);

        //Assert
        await Assert.That(result.Errors.Count).IsEqualTo(MaintenanceResponseParser.MaxReportedErrors);
        await Assert.That((int)result.FirstError.Type).IsEqualTo(502);
    }
}
