using ErrorOr;

namespace RoomBooking.WebAPI.Features.Maintenance.Services;

public interface IMaintenanceClient
{
    /// <summary>
    /// The full current list of maintenance windows, validated as a whole (see <see cref="MaintenanceResponseParser"/>), or the
    /// errors that make the import fail. Room ids are not checked against the database here.
    /// </summary>
    ValueTask<ErrorOr<IReadOnlyList<MaintenanceWindowData>>> GetWindowsAsync(CancellationToken cancellationToken);
}
