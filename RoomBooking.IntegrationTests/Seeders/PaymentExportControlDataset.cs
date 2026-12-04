using Microsoft.EntityFrameworkCore;

namespace RoomBooking.IntegrationTests.Seeders;

/// <summary>
/// The control dataset of the accounting export, <c>docs/accounting/payment-export-control-dataset.sql</c>. Tests run the same file
/// people run by hand, and compare the export with <c>docs/accounting/payments-2020-01-15.expected.csv</c>.
/// </summary>
public static class PaymentExportControlDataset
{
    private const string Folder = "ControlData";

    /// <summary>The day whose export the expected file holds.</summary>
    public static DateOnly Date { get; } = new(2020, 1, 15);
    public static string ExpectedCsvPath { get; } = Path.Combine(AppContext.BaseDirectory, Folder, "payments-2020-01-15.expected.csv");
    private static string ScriptPath { get; } = Path.Combine(AppContext.BaseDirectory, Folder, "payment-export-control-dataset.sql");

    public static async ValueTask AddPaymentExportControlDatasetAsync(this AppFixture app, CancellationToken cancellationToken)
    {
        string script = await File.ReadAllTextAsync(ScriptPath, cancellationToken);
        await app.ExecuteDbContextAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync(script, cancellationToken);
        });
    }
}
