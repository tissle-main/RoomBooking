using System.Net;
using System.Globalization;
using RoomBooking.Testing;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.Roles;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Payments;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Payment.Export;
using RoomBooking.WebAPI.Features.Payment.Export.Services;

namespace RoomBooking.IntegrationTests.Features.Payment;

/// <summary>
/// The accounting export over HTTP: the control dataset gives exactly the expected file, and payments made through the provider
/// simulator are exported once each, however often the webhook is delivered.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class ExportPaymentsTests(AppFixture thisApp)
{
    private static string HeaderLine { get; } = string.Join(',', CsvPaymentExportWriter.Header);

    /// <summary>2020-01-15 is the example of the Definition of Done; 2020-01-17 holds the late payment (<c>late_payment = true</c>).</summary>
    [Test]
    [Arguments("2020-01-15")]
    [Arguments("2020-01-17")]
    public async ValueTask ControlDataset_ShouldGiveExpectedFile(string date, CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        await thisApp.AddPaymentExportControlDatasetAsync(cancellationToken);
        DateOnly day = DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        byte[] expected = await File.ReadAllBytesAsync(PaymentExportControlDataset.ExpectedCsvPath(day), cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(day, cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("text/csv");
        await Assert.That(response.Content.Headers.ContentDisposition?.FileName?.Trim('"')).IsEqualTo($"payments-{date}.csv");
        byte[] actual = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        await Assert.That(Convert.ToHexString(actual)).IsEqualTo(Convert.ToHexString(expected));
    }

    [Test]
    public async ValueTask ControlDataset_ShouldExportTwoRowsSummingTo100Eur(CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        await thisApp.AddPaymentExportControlDatasetAsync(cancellationToken);

        //Act
        string[][] rows = await ExportRowsAsync(PaymentExportControlDataset.Date, cancellationToken);

        //Assert: 100 USD -> 80 EUR and 20 EUR -> 20 EUR; the declined, pending and other-day payments are not there.
        await Assert.That(rows.Select(row => row[1])).IsEquivalentTo(["pay_control_usd_100", "pay_control_eur_20"]);
        await Assert.That(SumEur(rows)).IsEqualTo(100.00m);
    }

    [Test]
    [Arguments("2020-01-16", "pay_control_midnight")]
    [Arguments("2020-01-14", "pay_control_day_before")]
    [Arguments("2020-01-17", "pay_control_late")]
    public async ValueTask ControlDataset_ShouldExportPaymentByDayOfConfirmation(string date, string providerPaymentId, CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        await thisApp.AddPaymentExportControlDatasetAsync(cancellationToken);

        //Act
        string[][] rows = await ExportRowsAsync(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), cancellationToken);

        //Assert
        await Assert.That(rows.Select(row => row[1])).IsEquivalentTo([providerPaymentId]);
    }

    [Test]
    public async ValueTask DayWithoutPayments_ShouldGiveHeaderOnly(CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        await thisApp.AddPaymentExportControlDatasetAsync(cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(new DateOnly(2020, 1, 20), cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        await Assert.That(await response.Content.ReadAsStringAsync(cancellationToken)).IsEqualTo(HeaderLine + CsvPaymentExportWriter.LineEnd);
    }

    [Test]
    public async ValueTask RepeatedExport_ShouldGiveSameBytes(CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        await thisApp.AddPaymentExportControlDatasetAsync(cancellationToken);

        //Act
        byte[] first = await ExportBytesAsync(PaymentExportControlDataset.Date, cancellationToken);
        byte[] second = await ExportBytesAsync(PaymentExportControlDataset.Date, cancellationToken);

        //Assert
        await Assert.That(Convert.ToHexString(second)).IsEqualTo(Convert.ToHexString(first));
    }

    [Test]
    public async ValueTask PaymentsThroughSimulator_ShouldBeExportedOnce_WhenWebhookIsRepeated(CancellationToken cancellationToken)
    {
        //Arrange: the Testing environment converts with the fixed rate 1 USD = 0.8 EUR.
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        BookingEntity usdBooking = await AddPendingBookingAsync(room, user, TestBookings.DefaultStart, cancellationToken);
        BookingEntity eurBooking = await AddPendingBookingAsync(room, user, TestBookings.DefaultStart.AddHours(2), cancellationToken);
        PayForBookingResponse usdPayment = await thisApp.PayAndSucceedAsync(new PayForBookingCommand(usdBooking.Id, 100m, "USD"), cancellationToken);
        PayForBookingResponse eurPayment = await thisApp.PayAndSucceedAsync(new PayForBookingCommand(eurBooking.Id, 20m, "EUR"), cancellationToken);

        //Act: the same event again, then a failure after the success; both are ignored by the webhook.
        await thisApp.SimulateAsync("redeliver", usdPayment.ProviderPaymentId, cancellationToken);
        await thisApp.SimulateAsync("late-fail", usdPayment.ProviderPaymentId, cancellationToken);
        await thisApp.SimulateAsync("redeliver", eurPayment.ProviderPaymentId, cancellationToken);

        //Assert: the customer paid; the accountant exports.
        await thisApp.AddAccountantAndLoginAsync(cancellationToken);
        DateOnly confirmedOn = await GetConfirmationDateAsync(usdPayment.AttemptId, cancellationToken);
        string[][] rows = await ExportRowsAsync(confirmedOn, cancellationToken);
        await Assert.That(rows.Select(row => row[0])).IsEquivalentTo([usdPayment.AttemptId.ToString(), eurPayment.AttemptId.ToString()]);
        string[] usdRow = rows.Single(row => row[0] == usdPayment.AttemptId.ToString());
        await Assert.That(usdRow[2]).IsEqualTo(usdBooking.Id.ToString());
        await Assert.That(string.Join(',', usdRow[4..])).IsEqualTo("100.00,USD,0.800000000000,80.00,false");
        await Assert.That(SumEur(rows)).IsEqualTo(100.00m);
    }

    /// <summary>
    /// Payments made before rates were stored: one in EUR, filled by the migration with the rate 1, and one in USD, whose rate is
    /// unknown and stays null. The USD one is exported with <c>unknown</c> instead of a rate and an amount in EUR.
    /// </summary>
    [Test]
    public async ValueTask LegacyPayments_ShouldExportUnknownEurAmountOnlyWithoutRate(CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: false, cancellationToken);
        BookingEntity booking = await AddPendingBookingAsync(room, user, TestBookings.DefaultStart, cancellationToken);
        DateOnly day = new(2020, 1, 20);
        DateTime confirmedAt = day.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        PaymentAttemptEntity eur = new()
        {
            BookingId = booking.Id, ProviderPaymentId = "pay_legacy_eur", Amount = 20m, Currency = "EUR",
            AmountTarget = 20m, ExchangeRate = 1m, ExchangeRateDate = day, ExchangeRateSource = "Identity",
            Status = PaymentAttemptStatus.Succeeded, CreatedAt = confirmedAt, CompletedAt = confirmedAt
        };
        PaymentAttemptEntity usd = new()
        {
            BookingId = booking.Id, ProviderPaymentId = "pay_legacy_usd", Amount = 100m, Currency = "USD",
            Status = PaymentAttemptStatus.Succeeded, CreatedAt = confirmedAt, CompletedAt = confirmedAt.AddMinutes(1)
        };
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.PaymentAttempts.AddRangeAsync([eur, usd], cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        });

        //Act
        string[][] rows = await ExportRowsAsync(day, cancellationToken);

        //Assert
        await Assert.That(rows.Length).IsEqualTo(2);
        await Assert.That(string.Join(',', rows[0][4..])).IsEqualTo("20.00,EUR,1.000000000000,20.00,false");
        await Assert.That(string.Join(',', rows[1][4..])).IsEqualTo("100.00,USD,unknown,unknown,false");
    }

    [Test]
    public async ValueTask Export_ShouldReturn401_WithoutAccessToken(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(PaymentExportControlDataset.Date, cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Export_ShouldReturn403_ForUserWithoutAccountantRole(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(PaymentExportControlDataset.Date, cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
    }

    [Test]
    public async ValueTask Export_ShouldNeedNewLogin_AfterAccountantRoleIsGiven(CancellationToken cancellationToken)
    {
        //Arrange: the access token carries the roles the user had at login.
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, string password) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        await thisApp.AddToRoleAsync(user, RoleEntityConfiguration.AccountantRoleId, cancellationToken);

        //Act
        using HttpResponseMessage withOldToken = await thisApp.HttpClient.SendExportPaymentsAsync(PaymentExportControlDataset.Date, cancellationToken);
        await thisApp.AuthenticateAsAsync(user, password, cancellationToken);
        using HttpResponseMessage withNewToken = await thisApp.HttpClient.SendExportPaymentsAsync(PaymentExportControlDataset.Date, cancellationToken);

        //Assert
        await withOldToken.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        await withNewToken.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Test]
    [Arguments(null)]
    [Arguments("15.01.2020")]
    [Arguments("2020-02-30")]
    public async ValueTask Export_ShouldReturn400_ForMissingOrInvalidDate(string? date, CancellationToken cancellationToken)
    {
        //Arrange
        await PrepareAsync(cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(date, cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.BadRequest);
    }

    /// <summary>Clears the database and signs in an accountant, the only role allowed to export.</summary>
    private async ValueTask PrepareAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAccountantAndLoginAsync(cancellationToken);
    }

    private async ValueTask<BookingEntity> AddPendingBookingAsync(RoomEntity room, UserEntity user, DateTimeOffset start, CancellationToken cancellationToken)
    {
        return await thisApp.AddBookingAsync(
            TestBookings.Create(
                room.Id,
                user.Id,
                start: start,
                end: start.AddHours(1),
                paymentState: BookingPaymentState.PendingPayment,
                pendingPaymentExpiresAt: TestBookings.ActivePaymentExpiresAt
            ),
            cancellationToken
        );
    }

    private async ValueTask<DateOnly> GetConfirmationDateAsync(Guid attemptId, CancellationToken cancellationToken)
    {
        DateTime completedAt = await thisApp.ExecuteDbContextAsync(async db =>
            await db.PaymentAttempts.AsNoTracking().Where(a => a.Id == attemptId).Select(a => a.CompletedAt!.Value).SingleAsync(cancellationToken));
        return DateOnly.FromDateTime(completedAt);
    }

    private async ValueTask<byte[]> ExportBytesAsync(DateOnly date, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await thisApp.HttpClient.SendExportPaymentsAsync(date, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>The data rows of the export split into fields; the values in these tests never need CSV quoting.</summary>
    private async ValueTask<string[][]> ExportRowsAsync(DateOnly date, CancellationToken cancellationToken)
    {
        string csv = CsvPaymentExportWriter.Encoding.GetString(await ExportBytesAsync(date, cancellationToken));
        string[] lines = csv.Split(CsvPaymentExportWriter.LineEnd);
        await Assert.That(lines[0]).IsEqualTo(HeaderLine);
        await Assert.That(lines[^1]).IsEqualTo("");
        return lines[1..^1].Select(line => line.Split(',')).ToArray();
    }

    private static decimal SumEur(string[][] rows)
    {
        int column = CsvPaymentExportWriter.Header.ToList().IndexOf("amount_eur");
        return rows.Sum(row => decimal.Parse(row[column], NumberStyles.Number, CultureInfo.InvariantCulture));
    }
}
