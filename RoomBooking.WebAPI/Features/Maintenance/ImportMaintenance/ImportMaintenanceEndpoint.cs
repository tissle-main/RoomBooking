using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;

public static class ImportMaintenanceEndpoint
{
    public const string UrlPath = "/api/maintenance/import";

    private static async Task<IResult> ImportMaintenance(
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<ImportMaintenanceResponse> result = await mediator.Send(new ImportMaintenanceCommand(), cancellationToken);
        return result.ToHttpResult();
    }

    public static void MapImportMaintenanceEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapPost(UrlPath, ImportMaintenance);
        builder.WithName(nameof(ImportMaintenance));
        builder.Produces<ImportMaintenanceResponse>(StatusCodes.Status200OK);
        builder.ProducesProblem(StatusCodes.Status401Unauthorized);
        builder.ProducesProblem(StatusCodes.Status403Forbidden);
        builder.ProducesProblem(StatusCodes.Status404NotFound);
        builder.ProducesProblem(StatusCodes.Status409Conflict);
        builder.ProducesProblem(StatusCodes.Status502BadGateway);
        builder.ProducesProblem(StatusCodes.Status504GatewayTimeout);
        //The policy is built here, not registered in AuthFeatureProvider, until the Admin role of RB-11 is merged.
        builder.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireRole(MaintenanceRoles.Admin));
    }
}
