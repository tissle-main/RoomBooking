using ErrorOr;
using Mediator;

namespace RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;

/// <summary>Replaces the stored maintenance windows with the full list from the maintenance service.</summary>
public sealed record class ImportMaintenanceCommand : ICommand<ErrorOr<ImportMaintenanceResponse>>;
