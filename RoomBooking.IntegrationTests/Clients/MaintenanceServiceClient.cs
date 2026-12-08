using System.Text.Json;
using WireMock.Admin.Mappings;
using RoomBooking.WebAPI.Features.Maintenance.Services;

namespace RoomBooking.IntegrationTests.Clients;

/// <summary>
/// Sets what the WireMock.Net maintenance service answers to <c>GET /maintenance-windows</c>, through its admin API. The test
/// mapping has a fixed id and a higher priority than the AppHost's static mapping, so each call replaces the previous answer,
/// and <see cref="AppFixture.ResetAsync"/> deletes it to bring back the static one.
/// </summary>
public static class MaintenanceServiceClient
{
    /// <summary>The id of the mapping tests post; posting a mapping with the same id replaces it.</summary>
    public static Guid TestMappingId { get; } = Guid.Parse("c9a7d3e1-2b4f-4c6a-8e0d-1f3b5a7c9e21");

    /// <summary>One window as the maintenance service sends it.</summary>
    public sealed record class Window(string ExternalId, Guid RoomId, DateTimeOffset Start, DateTimeOffset End);

    /// <summary>Answers with the full list <paramref name="windows"/>.</summary>
    public static async ValueTask SetMaintenanceWindowsAsync(this AppFixture app, CancellationToken cancellationToken, params Window[] windows)
    {
        string body = JsonSerializer.Serialize(windows.Select(window => new Dictionary<string, string>
        {
            [MaintenanceResponseParser.ExternalIdProperty] = window.ExternalId,
            [MaintenanceResponseParser.RoomIdProperty] = window.RoomId.ToString(),
            [MaintenanceResponseParser.StartProperty] = window.Start.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            [MaintenanceResponseParser.EndProperty] = window.End.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ")
        }));
        await app.SetMaintenanceResponseAsync(200, body, cancellationToken);
    }

    /// <summary>Answers with any status and body, after <paramref name="delay"/> when given.</summary>
    public static async ValueTask SetMaintenanceResponseAsync(
        this AppFixture app,
        int statusCode,
        string body,
        CancellationToken cancellationToken,
        TimeSpan? delay = null
    )
    {
        MappingModel mapping = new()
        {
            Guid = TestMappingId,
            Title = "Integration test answer",
            Priority = 1,
            Request = new RequestModel { Path = MaintenanceClient.WindowsPath, Methods = ["GET"] },
            Response = new ResponseModel
            {
                StatusCode = statusCode,
                Headers = new Dictionary<string, object> { ["Content-Type"] = "application/json" },
                Body = body,
                Delay = delay is null ? null : (int)delay.Value.TotalMilliseconds
            }
        };
        await app.MaintenanceServiceAdmin.PostMappingAsync(mapping, cancellationToken);
    }

    /// <summary>Removes the test answer, so the service answers from the AppHost's static mapping again.</summary>
    public static async ValueTask ResetMaintenanceResponseAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        IList<MappingModel> mappings = await app.MaintenanceServiceAdmin.GetMappingsAsync(cancellationToken);
        if(mappings.Any(mapping => mapping.Guid == TestMappingId))
        {
            await app.MaintenanceServiceAdmin.DeleteMappingAsync(TestMappingId, cancellationToken);
        }
    }
}
