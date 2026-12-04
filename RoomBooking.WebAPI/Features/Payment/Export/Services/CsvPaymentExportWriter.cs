using System.Globalization;
using System.Text;
using RoomBooking.WebAPI.Features.ExchangeRates.Services;

namespace RoomBooking.WebAPI.Features.Payment.Export.Services;

/// <summary>
/// Writes the payment export as RFC 4180 CSV that does not depend on any locale: comma separator, CRLF line ends, a dot as the
/// decimal separator, amounts with 2 decimals, rates with 12, times in ISO 8601 UTC, flags as <c>true</c>/<c>false</c>, in UTF-8
/// without a byte order mark.
/// An amount in EUR that is not known (an older payment in another currency, made before rates were stored) is written as
/// <see cref="Unknown"/> in both <c>exchange_rate</c> and <c>amount_eur</c>, never as a number.
/// The header is always written, so a day without payments gives a file with the header only.
/// </summary>
public sealed class CsvPaymentExportWriter : IPaymentExportWriter
{
    public const string LineEnd = "\r\n";
    public const string ConfirmedAtFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
    /// <summary>The value of <c>exchange_rate</c> and <c>amount_eur</c> when the payment's amount in EUR is unknown.</summary>
    public const string Unknown = "unknown";

    public static IReadOnlyList<string> Header { get; } = [
        "payment_id",
        "provider_payment_id",
        "booking_id",
        "confirmed_at_utc",
        "amount",
        "currency",
        "exchange_rate",
        "amount_eur",
        "late_payment"
    ];

    /// <summary>UTF-8 without a byte order mark.</summary>
    public static Encoding Encoding { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    #region IPaymentExportWriter
    public string ContentType => "text/csv; charset=utf-8";
    public string FileExtension => "csv";

    public byte[] Write(IReadOnlyList<PaymentExportRow> rows)
    {
        StringBuilder csv = new();
        AppendLine(csv, Header);
        foreach(PaymentExportRow row in rows)
        {
            AppendLine(csv, [
                row.PaymentId.ToString("D"),
                row.ProviderPaymentId,
                row.BookingId.ToString("D"),
                row.ConfirmedAtUtc.ToString(ConfirmedAtFormat, CultureInfo.InvariantCulture),
                FormatDecimal(row.Amount, CurrencyConversion.AmountDecimals),
                row.Currency,
                FormatDecimal(row.ExchangeRate, CurrencyConversion.RateDecimals),
                FormatDecimal(row.AmountEur, CurrencyConversion.AmountDecimals),
                row.IsLate ? "true" : "false"
            ]);
        }
        return Encoding.GetBytes(csv.ToString());
    }
    #endregion

    private static string FormatDecimal(decimal? value, int decimals)
    {
        return value?.ToString($"F{decimals}", CultureInfo.InvariantCulture) ?? Unknown;
    }

    private static void AppendLine(StringBuilder csv, IReadOnlyList<string> fields)
    {
        for(int index = 0; index < fields.Count; index++)
        {
            if(index > 0)
            {
                csv.Append(',');
            }
            AppendField(csv, fields[index]);
        }
        csv.Append(LineEnd);
    }

    /// <summary>Quotes a field that contains a comma, a quote or a line break, and doubles the quotes inside it.</summary>
    private static void AppendField(StringBuilder csv, string field)
    {
        if(field.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            csv.Append(field);
            return;
        }
        csv.Append('"').Append(field.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }
}
