using ErrorOr;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomBooking.WebAPI.Features.Maintenance.Options;

namespace RoomBooking.WebAPI.Features.Maintenance.Services;

public sealed class MaintenanceClient(
    HttpClient thisHttpClient,
    IOptions<MaintenanceOptions> thisOptions,
    ILogger<MaintenanceClient> thisLogger
) : IMaintenanceClient
{
    public const string WindowsPath = "/maintenance-windows";

    #region IMaintenanceClient
    public async ValueTask<ErrorOr<IReadOnlyList<MaintenanceWindowData>>> GetWindowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            //The default completion option reads the whole body within HttpClient.Timeout, so a slow body is a timeout too.
            using HttpResponseMessage response = await thisHttpClient.GetAsync(WindowsPath, cancellationToken);
            if(!response.IsSuccessStatusCode)
            {
                thisLogger.LogWarning("Maintenance service answered {StatusCode}; the import is rejected.", (int)response.StatusCode);
                return MaintenanceErrors.SourceUnavailable($"status code {(int)response.StatusCode}");
            }
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            ErrorOr<IReadOnlyList<MaintenanceWindowData>> windows = MaintenanceResponseParser.Parse(body);
            if(windows.IsError)
            {
                thisLogger.LogWarning(
                    "Maintenance service answered with an invalid list; the import is rejected: {Errors}",
                    string.Join("; ", windows.Errors.Select(error => error.Description))
                );
            }
            return windows;
        }
        catch(HttpRequestException exception)
        {
            thisLogger.LogWarning(exception, "Maintenance service request failed; the import is rejected.");
            return MaintenanceErrors.SourceUnavailable(exception.Message);
        }
        //HttpClient.Timeout throws TaskCanceledException; a resilience timeout, if one is ever added, throws TimeoutRejectedException.
        catch(Exception exception) when(exception is TimeoutRejectedException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            thisLogger.LogWarning(exception, "Maintenance service did not answer in time; the import is rejected.");
            return MaintenanceErrors.SourceTimeout(thisOptions.Value.TimeoutSeconds);
        }
    }
    #endregion
}
