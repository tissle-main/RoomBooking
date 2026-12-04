using Mediator;

namespace RoomBooking.WebAPI.Features.Payment.Export;

/// <summary>Successful payments confirmed during the UTC day <paramref name="Date"/>, whatever the date of the booking itself.</summary>
public sealed record class ExportPaymentsQuery(DateOnly Date) : IQuery<IReadOnlyList<PaymentExportRow>>;
