namespace RoomBooking.WebAPI.Features.Payment.Export.Services;

/// <summary>
/// Turns the rows of the payment export into a file. The rows and their order come from <see cref="ExportPaymentsQuery"/>;
/// an implementation only decides the format, so another format (such as XLSX or JSON) is a new implementation.
/// </summary>
public interface IPaymentExportWriter
{
    /// <summary>The media type of the file, for example <c>text/csv; charset=utf-8</c>.</summary>
    string ContentType { get; }

    /// <summary>The file name extension without the dot, for example <c>csv</c>.</summary>
    string FileExtension { get; }

    /// <summary>The whole file. Rows are written in the given order; no rows still give a valid file (for CSV, the header only).</summary>
    byte[] Write(IReadOnlyList<PaymentExportRow> rows);
}
