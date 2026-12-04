using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>
/// The control dataset of the accounting export, <c>docs/accounting/payment-export-control-dataset.sql</c>. Tests run the same file
/// people run by hand, and compare the export with the expected files next to it: <c>payments-2020-01-15.expected.csv</c>
/// (the Definition of Done example) and <c>payments-2020-01-17.expected.csv</c> (a late payment).
/// </summary>
public static class PaymentExportControlDataset
{
    private const string Folder = "ControlData";

    /// <summary>The day of the Definition of Done example: two rows summing to 100.00 EUR.</summary>
    public static DateOnly Date { get; } = new(2020, 1, 15);
    private static string ScriptPath { get; } = Path.Combine(AppContext.BaseDirectory, Folder, "payment-export-control-dataset.sql");

    /// <summary>The expected export of <paramref name="date"/>, for example <c>payments-2020-01-15.expected.csv</c>.</summary>
    public static string ExpectedCsvPath(DateOnly date)
    {
        return Path.Combine(AppContext.BaseDirectory, Folder, $"payments-{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.expected.csv");
    }

    public static async ValueTask AddPaymentExportControlDatasetAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        string script = await File.ReadAllTextAsync(ScriptPath, cancellationToken);
        await app.ExecuteDbContextAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync(script, cancellationToken);
        });
    }
}
