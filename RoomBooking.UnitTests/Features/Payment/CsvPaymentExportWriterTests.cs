using System.Globalization;
using RoomBooking.WebAPI.Features.Payment.Export;
using RoomBooking.WebAPI.Features.Payment.Export.Services;

namespace RoomBooking.UnitTests.Features.Payment;

public sealed class CsvPaymentExportWriterTests
{
    private const string Header = "payment_id,provider_payment_id,booking_id,confirmed_at_utc,amount,currency,exchange_rate,amount_eur,late_payment";

    private static PaymentExportRow UsdRow { get; } = new(
        Guid.Parse("c0000000-0000-0000-0003-000000000001"),
        "pay_123",
        Guid.Parse("c0000000-0000-0000-0002-000000000001"),
        new DateTime(2020, 1, 15, 9, 30, 0, DateTimeKind.Utc),
        100m,
        "USD",
        0.8m,
        80m,
        IsLate: false
    );

    private readonly CsvPaymentExportWriter thisWriter = new();

    [Test]
    public async ValueTask Write_ShouldGiveHeaderOnly_WithoutRows()
    {
        //Act
        string csv = WriteText([]);

        //Assert
        await Assert.That(csv).IsEqualTo(Header + "\r\n");
    }

    [Test]
    public async ValueTask Write_ShouldFormatAmountsRateAndTimeWithFixedDecimals()
    {
        //Act
        string csv = WriteText([UsdRow]);

        //Assert
        await Assert.That(csv).IsEqualTo(
            Header + "\r\n"
            + "c0000000-0000-0000-0003-000000000001,pay_123,c0000000-0000-0000-0002-000000000001,"
            + "2020-01-15T09:30:00.0000000Z,100.00,USD,0.800000000000,80.00,false\r\n"
        );
    }

    [Test]
    public async ValueTask Write_ShouldMarkLatePaymentWithTrue()
    {
        //Act
        string csv = WriteText([UsdRow with { IsLate = true }]);

        //Assert
        await Assert.That(csv).EndsWith(",80.00,true\r\n");
    }

    /// <summary>An older payment in another currency than EUR, made before rates were stored: its amount in EUR is unknown, not zero.</summary>
    [Test]
    public async ValueTask Write_ShouldWriteUnknown_WhenAmountInEurIsUnknown()
    {
        //Act
        string csv = WriteText([UsdRow with { ExchangeRate = null, AmountEur = null }]);

        //Assert
        await Assert.That(csv).EndsWith(",100.00,USD,unknown,unknown,false\r\n");
        await Assert.That(csv.Split("\r\n")[0]).IsEqualTo(Header);
    }

    [Test]
    public async ValueTask Write_ShouldKeepSubSecondPrecisionOfConfirmationTime()
    {
        //Arrange
        PaymentExportRow row = UsdRow with { ConfirmedAtUtc = new DateTime(2020, 1, 16, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1) };

        //Act
        string csv = WriteText([row]);

        //Assert
        await Assert.That(csv).Contains(",2020-01-15T23:59:59.9999999Z,");
    }

    [Test]
    [Arguments("uk-UA")]
    [Arguments("de-DE")]
    [Arguments("en-US")]
    public async ValueTask Write_ShouldNotDependOnCurrentCulture(string cultureName)
    {
        //Arrange
        CultureInfo previous = CultureInfo.CurrentCulture;
        string invariant = WriteText([UsdRow]);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            //Act
            string csv = WriteText([UsdRow]);

            //Assert
            await Assert.That(csv).IsEqualTo(invariant);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public async ValueTask Write_ShouldQuoteFieldWithCommaOrQuote()
    {
        //Arrange
        PaymentExportRow row = UsdRow with { ProviderPaymentId = "pay,\"x\"" };

        //Act
        string csv = WriteText([row]);

        //Assert
        await Assert.That(csv).Contains(",\"pay,\"\"x\"\"\",");
    }

    [Test]
    public async ValueTask Write_ShouldBeUtf8WithoutByteOrderMark()
    {
        //Act
        byte[] bytes = thisWriter.Write([]);

        //Assert
        await Assert.That(bytes[0]).IsEqualTo((byte)'p');
    }

    [Test]
    public async ValueTask FileName_ShouldContainDateAndWriterExtension()
    {
        //Act
        string fileName = ExportPaymentsEndpoint.FileName(new DateOnly(2020, 1, 15), thisWriter);

        //Assert
        await Assert.That(thisWriter.ContentType).IsEqualTo("text/csv; charset=utf-8");
        await Assert.That(fileName).IsEqualTo("payments-2020-01-15.csv");
    }

    private string WriteText(IReadOnlyList<PaymentExportRow> rows)
    {
        return CsvPaymentExportWriter.Encoding.GetString(thisWriter.Write(rows));
    }
}
