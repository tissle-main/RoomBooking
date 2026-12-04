using System.Globalization;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Features.Auth;
using RoomBooking.WebAPI.Features.Payment.Export.Services;

namespace RoomBooking.WebAPI.Features.Payment.Export;

public static class ExportPaymentsEndpoint
{
    public const string UrlPath = "/api/payments/export";

    /// <summary>The file of successful payments confirmed during the UTC day <paramref name="date"/> (<c>yyyy-MM-dd</c>).</summary>
    private static async Task<IResult> ExportPayments(
        [FromQuery] DateOnly date,
        [FromServices] IMediator mediator,
        [FromServices] IPaymentExportWriter writer,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<PaymentExportRow> rows = await mediator.Send(new ExportPaymentsQuery(date), cancellationToken);
        return Results.File(writer.Write(rows), writer.ContentType, FileName(date, writer));
    }

    /// <summary>The download name, for example <c>payments-2026-12-01.csv</c>.</summary>
    public static string FileName(DateOnly date, IPaymentExportWriter writer)
    {
        return $"payments-{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.{writer.FileExtension}";
    }

    public static void MapExportPaymentsEndpoint(this WebApplication app)
    {
        RouteHandlerBuilder builder = app.MapGet(UrlPath, ExportPayments);
        builder.WithName(nameof(ExportPayments));
        builder.Produces(StatusCodes.Status200OK, contentType: "text/csv");
        builder.ProducesProblem(StatusCodes.Status400BadRequest);
        builder.ProducesProblem(StatusCodes.Status401Unauthorized);
        builder.ProducesProblem(StatusCodes.Status403Forbidden);
        builder.RequireAuthorization(AuthPolicies.Accountant);
    }
}
