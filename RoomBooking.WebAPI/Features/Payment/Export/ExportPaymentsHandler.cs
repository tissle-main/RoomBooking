using Mediator;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data;
using RoomBooking.Data.Entities.Payments;

namespace RoomBooking.WebAPI.Features.Payment.Export;

/// <summary>
/// Reads the payment attempts that succeeded during the UTC day <c>[date 00:00, date+1 00:00)</c>, so a payment confirmed exactly at
/// midnight belongs to the new day. The confirmation time is <see cref="PaymentAttemptEntity.CompletedAt"/>, set once by the first
/// <c>payment.succeeded</c> webhook; repeated deliveries and late failures do not change it, so every payment gives exactly one row.
/// Payments that need a refund (late or for a taken period) are included: the money was received.
/// </summary>
public sealed class ExportPaymentsHandler(AppDbContext thisDbContext) : IQueryHandler<ExportPaymentsQuery, IReadOnlyList<PaymentExportRow>>
{
    #region IQueryHandler<ExportPaymentsQuery, IReadOnlyList<PaymentExportRow>>
    public async ValueTask<IReadOnlyList<PaymentExportRow>> Handle(ExportPaymentsQuery query, CancellationToken cancellationToken)
    {
        DateTime dayStart = query.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime dayEnd = query.Date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        //Ordered by confirmation time, then by payment_id as it is written in the file, so exporting unchanged data again gives
        //the same rows in the same order. SQL Server compares uniqueidentifier values starting from their last bytes, which is not
        //the order of their text, so the id is compared as text.
        return await thisDbContext.PaymentAttempts.AsNoTracking()
            .Where(a => a.Status == PaymentAttemptStatus.Succeeded && a.CompletedAt >= dayStart && a.CompletedAt < dayEnd)
            .OrderBy(a => a.CompletedAt)
            .ThenBy(a => a.Id.ToString())
            .Select(a => new PaymentExportRow(
                a.Id,
                a.ProviderPaymentId ?? "",
                a.BookingId,
                DateTime.SpecifyKind(a.CompletedAt!.Value, DateTimeKind.Utc),
                a.Amount,
                a.Currency,
                a.ExchangeRate,
                a.AmountTarget,
                //The same rule as the webhook's late payment: the hold had ended at the moment of confirmation. The hold end is
                //set once when the booking is created, so the stored values give the same answer the webhook got.
                a.Booking!.PendingPaymentExpireAt <= a.CompletedAt!.Value
            ))
            .ToArrayAsync(cancellationToken);
    }
    #endregion
}
