using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RoomBooking.AppHost.Extensions;
using RoomBooking.Data.Entities.Bookings;
using RoomBooking.Data.Entities.Maintenance;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Clients;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.ServiceDefaults;
using RoomBooking.Testing;
using RoomBooking.WebAPI.Features.Bookings;
using RoomBooking.WebAPI.Features.Bookings.Dtos;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;
using RoomBooking.WebAPI.Features.Bookings.PayForBooking;
using RoomBooking.WebAPI.Features.Email.Services;
using RoomBooking.WebAPI.Features.Maintenance;
using RoomBooking.WebAPI.Features.Maintenance.ImportMaintenance;
using RoomBooking.WebAPI.Features.Payment.Webhook;
using static RoomBooking.IntegrationTests.Clients.MaintenanceServiceClient;

namespace RoomBooking.IntegrationTests.Features.Maintenance;

/// <summary>
/// RB-12: maintenance windows imported from the WireMock.Net maintenance service. The tests change the service's answer, which
/// every Web API instance shares, so they never run in parallel (the whole assembly is NotInParallel).
/// </summary>
[NotInParallel]
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class MaintenanceImportTests(AppFixture thisApp)
{
    /// <summary>Support address from the AppHost's appsettings.Testing.json.</summary>
    private const string SupportAddress = "support@example.test";
    private static DateOnly Day { get; } = DateOnly.FromDateTime(TestBookings.DefaultStart.UtcDateTime);
    private static DateTimeOffset At(int hour, int minute = 0)
    {
        return new DateTimeOffset(Day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);
    }

    [Test]
    public async ValueTask Booking_ShouldConflictDuringMaintenance_AndSucceedFromItsEnd(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);

        //Act
        using HttpResponseMessage during = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id, At(10, 30), At(10, 45)), cancellationToken);
        using HttpResponseMessage after = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id, At(11), At(12)), cancellationToken);
        (HttpResponseMessage scheduleMessage, IBookingDto[]? schedule) = await thisApp.HttpClient.SendGetActiveBookingsAndReadAsync(new GetActiveBookingsQuery(room.Id, Day), cancellationToken);
        scheduleMessage.Dispose();

        //Assert
        await ShouldBeProblemAsync(during, HttpStatusCode.Conflict, BookingErrors.BookingRoomUnderMaintenanceErrorCode);
        await after.ShouldHaveStatusAsync(HttpStatusCode.OK);
        await Assert.That(schedule).IsNotNull();
        MaintenancePeriodDto[] maintenance = schedule!.OfType<MaintenancePeriodDto>().ToArray();
        await Assert.That(maintenance).Count().IsEqualTo(1);
        await Assert.That(maintenance[0].Reason).IsEqualTo("Технічні роботи");
        await Assert.That(maintenance[0].StartTime).IsEqualTo(At(10));
        await Assert.That(maintenance[0].EndTime).IsEqualTo(At(11));
        await Assert.That(schedule!.OfType<BookingDto>().Select(b => b.StartTime)).IsEquivalentTo([At(11)]);
    }

    [Test]
    public async ValueTask Schedule_ShouldSerializeMaintenanceWithItsReason(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);

        //Act
        using HttpResponseMessage response = await admin.HttpClient.SendGetActiveBookingsAsync(new GetActiveBookingsQuery(room.Id, Day), cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        JsonElement entry = json.RootElement.EnumerateArray().Single();
        await Assert.That(entry.GetProperty("$type").GetString()).IsEqualTo("maintenancePeriod");
        await Assert.That(entry.GetProperty("reason").GetString()).IsEqualTo("Технічні роботи");
    }

    [Test]
    public async ValueTask Reimport_WithSameExternalId_ShouldUpdateTheOneRecord(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        RoomEntity otherRoom = await thisApp.AddRoomAsync(isFree: true, cancellationToken);
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", otherRoom.Id, At(13), At(15)));

        //Act
        ImportMaintenanceResponse result = await ImportShouldSucceedAsync(admin, cancellationToken);

        //Assert
        await Assert.That(result).IsEqualTo(new ImportMaintenanceResponse(1, 0, 1, 0, result.ConflictingBookingIds));
        MaintenanceWindowEntity[] stored = await GetStoredWindowsAsync(cancellationToken);
        await Assert.That(stored).Count().IsEqualTo(1);
        await Assert.That(stored[0].ExternalId).IsEqualTo("FAC-1");
        await Assert.That(stored[0].RoomId).IsEqualTo(otherRoom.Id);
        await Assert.That(stored[0].StartTime).IsEqualTo(At(13));
        await Assert.That(stored[0].EndTime).IsEqualTo(At(15));
    }

    [Test]
    public async ValueTask Reimport_WithoutTheWindow_ShouldMakeTheSlotAvailableAgain(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        using HttpResponseMessage refused = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id, At(10, 30), At(10, 45)), cancellationToken);
        await refused.ShouldHaveStatusAsync(HttpStatusCode.Conflict);
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken);

        //Act
        ImportMaintenanceResponse result = await ImportShouldSucceedAsync(admin, cancellationToken);
        using HttpResponseMessage booked = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id, At(10, 30), At(10, 45)), cancellationToken);

        //Assert
        await Assert.That(result).IsEqualTo(new ImportMaintenanceResponse(0, 0, 0, 1, result.ConflictingBookingIds));
        await Assert.That(await GetStoredWindowsAsync(cancellationToken)).IsEmpty();
        await booked.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Test]
    public async ValueTask Timeout_ShouldKeepTheLastImportedSchedule(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);
        MaintenanceWindowEntity[] before = await GetStoredWindowsAsync(cancellationToken);
        //Maintenance:TimeoutSeconds is 3 in appsettings.Testing.json; an empty list would delete the window if it arrived.
        await thisApp.SetMaintenanceResponseAsync(200, "[]", cancellationToken, delay: TimeSpan.FromSeconds(8));

        //Act
        using HttpResponseMessage response = await admin.HttpClient.PostAsync(ImportMaintenanceEndpoint.UrlPath, content: null, cancellationToken);

        //Assert
        await ShouldBeProblemAsync(response, HttpStatusCode.GatewayTimeout, MaintenanceErrors.SourceTimeoutErrorCode);
        await ShouldKeepScheduleAsync(before, room, cancellationToken);
    }

    [Test]
    [Arguments(200, "not json")]
    [Arguments(200, "{\"windows\": []}")]
    [Arguments(200, "[{\"externalId\": \"FAC-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T12:00:00Z\"}]")]
    [Arguments(200, "[{\"externalId\": \"FAC-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T12:00:00Z\", \"end\": \"2030-01-01T11:00:00Z\"}]")]
    [Arguments(200, "[{\"externalId\": \"FAC-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T12:00:00+02:00\", \"end\": \"2030-01-01T13:00:00+02:00\"}]")]
    [Arguments(200, "[{\"externalId\": \"FAC-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T12:00:00Z\", \"end\": \"2030-01-01T13:00:00Z\"}, {\"externalId\": \"fac-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T14:00:00Z\", \"end\": \"2030-01-01T15:00:00Z\"}]")]
    [Arguments(200, "[{\"externalId\": \"FAC-2\", \"roomId\": \"{room}\", \"start\": \"2030-01-01T12:00:00Z\", \"end\": \"2030-01-01T13:00:00Z\"}, {\"externalId\": \"FAC-3\", \"roomId\": \"6d1c2b3a-0000-4000-8000-000000000001\", \"start\": \"2030-01-01T12:00:00Z\", \"end\": \"2030-01-01T13:00:00Z\"}]")]
    [Arguments(500, "[]")]
    [Arguments(503, "")]
    public async ValueTask InvalidAnswer_ShouldRejectTheWholeImport_AndKeepTheLastSchedule(int statusCode, string body, CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        await ImportShouldSucceedAsync(admin, cancellationToken);
        MaintenanceWindowEntity[] before = await GetStoredWindowsAsync(cancellationToken);
        //Every invalid list also leaves out FAC-1, so a partial import would delete it.
        await thisApp.SetMaintenanceResponseAsync(statusCode, body.Replace("{room}", room.Id.ToString(), StringComparison.Ordinal), cancellationToken);

        //Act
        using HttpResponseMessage response = await admin.HttpClient.PostAsync(ImportMaintenanceEndpoint.UrlPath, content: null, cancellationToken);

        //Assert
        string expectedCode = statusCode == 200 ? MaintenanceErrors.SourceResponseInvalidErrorCode : MaintenanceErrors.SourceUnavailableErrorCode;
        await ShouldBeProblemAsync(response, HttpStatusCode.BadGateway, expectedCode);
        await ShouldKeepScheduleAsync(before, room, cancellationToken);
    }

    [Test]
    public async ValueTask Import_ShouldKeepAndListConfirmedBookingsItOverlaps(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        BookingEntity free = await AddBookingAsync(room, user, At(9, 30), At(10, 30), BookingPaymentState.NotRequired, cancellationToken);
        BookingEntity paid = await AddBookingAsync(room, user, At(14), At(15), BookingPaymentState.PaymentSucceded, cancellationToken);
        BookingEntity pending = await AddBookingAsync(room, user, At(10, 30), At(10, 45), BookingPaymentState.PendingPayment, cancellationToken);
        BookingEntity cancelled = await AddBookingAsync(room, user, At(10), At(11), BookingPaymentState.NotRequired, cancellationToken, cancelled: true);
        BookingEntity adjacent = await AddBookingAsync(room, user, At(11), At(12), BookingPaymentState.NotRequired, cancellationToken);
        await thisApp.SetMaintenanceWindowsAsync(
            cancellationToken,
            new Window("FAC-1", room.Id, At(10), At(11)),
            new Window("FAC-2", room.Id, At(14, 30), At(16))
        );

        //Act
        ImportMaintenanceResponse result = await ImportShouldSucceedAsync(admin, cancellationToken);

        //Assert
        await Assert.That(result.ConflictingBookingIds).IsEquivalentTo([free.Id, paid.Id]);
        await Assert.That(result.Created).IsEqualTo(2);
        Guid[] storedBookings = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().Where(b => !b.Cancelled && b.PaymentState != BookingPaymentState.PendingPayment).Select(b => b.Id).ToArrayAsync(cancellationToken));
        await Assert.That(storedBookings).IsEquivalentTo([free.Id, paid.Id, adjacent.Id]);
        await Assert.That(result.ConflictingBookingIds).DoesNotContain(pending.Id);
        await Assert.That(result.ConflictingBookingIds).DoesNotContain(cancelled.Id);
    }

    [Test]
    public async ValueTask SuccessfulPayment_DuringMaintenance_ShouldNotConfirm_AndShouldNotifySupport(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity booking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        using HttpResponseMessage pay = await thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);
        await pay.ShouldHaveStatusAsync(HttpStatusCode.Accepted);
        PayForBookingResponse payment = (await pay.Content.ReadFromJsonAsync<PayForBookingResponse>(cancellationToken))!;
        await using AdminSeeder.Admin admin = await thisApp.AddAdminAsync(cancellationToken);
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", booking.RoomId, booking.StartTime.AddMinutes(30), booking.EndTime.AddHours(1)));
        ImportMaintenanceResponse imported = await ImportShouldSucceedAsync(admin, cancellationToken);
        await Assert.That(imported.ConflictingBookingIds).IsEmpty();

        //Act
        SimulatorDelivery delivery = await thisApp.SimulateAsync("succeed", payment.ProviderPaymentId, cancellationToken);

        //Assert
        await delivery.ShouldHaveWebhookStatusAsync(HttpStatusCode.OK);
        await Assert.That(delivery.ReadWebhookResponse()?.Outcome).IsEqualTo(PaymentWebhookOutcome.Applied);
        BookingEntity stored = await thisApp.ExecuteDbContextAsync(async db =>
            await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == booking.Id, cancellationToken));
        await Assert.That(stored.PaymentState).IsNotEqualTo(BookingPaymentState.PaymentSucceded);
        await Assert.That(stored.PaymentTime).IsNull();
        JsonElement message = await thisApp.WaitForEmailAsync(SupportAddress, SupportEmailFactory.MaintenancePaymentSubject, cancellationToken, booking.Id.ToString());
        string text = await thisApp.GetEmailTextAsync(message, cancellationToken);
        await Assert.That(text).Contains($"ID бронювання: {booking.Id}");
        await Assert.That(text).Contains($"ID платежу в провайдера: {payment.ProviderPaymentId}");
    }

    [Test]
    public async ValueTask PayForBooking_DuringMaintenance_ShouldConflict(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (_, BookingEntity booking) = await thisApp.AddUserWithPendingBookingAsync(cancellationToken);
        await using AdminSeeder.Admin admin = await thisApp.AddAdminAsync(cancellationToken);
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", booking.RoomId, booking.StartTime, booking.EndTime));
        await ImportShouldSucceedAsync(admin, cancellationToken);

        //Act
        using HttpResponseMessage pay = await thisApp.HttpClient.SendPayForBookingAsync(TestCommands.PayForBooking(booking.Id), cancellationToken);

        //Assert
        await ShouldBeProblemAsync(pay, HttpStatusCode.Conflict, BookingErrors.BookingRoomUnderMaintenanceErrorCode);
        int attempts = await thisApp.ExecuteDbContextAsync(async db => await db.PaymentAttempts.CountAsync(cancellationToken));
        await Assert.That(attempts).IsEqualTo(0);
    }

    [Test]
    public async ValueTask Import_ShouldBeForAdministratorsOnly(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        using HttpClient anonymous = thisApp.CreateWebApiHttpClient(0);
        await thisApp.AddUserAndLoginAsync(cancellationToken);

        //Act
        using HttpResponseMessage anonymousResponse = await anonymous.PostAsync(ImportMaintenanceEndpoint.UrlPath, content: null, cancellationToken);
        using HttpResponseMessage userResponse = await thisApp.HttpClient.PostAsync(ImportMaintenanceEndpoint.UrlPath, content: null, cancellationToken);

        //Assert
        await anonymousResponse.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
        await userResponse.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
    }

    [Test]
    public async ValueTask AspireCommand_ShouldImportAsTheGivenAdministrator(CancellationToken cancellationToken)
    {
        //Arrange
        (AdminSeeder.Admin admin, RoomEntity room) = await ArrangeAsync(cancellationToken);
        await using AdminSeeder.Admin adminScope = admin;
        await thisApp.SetMaintenanceWindowsAsync(cancellationToken, new Window("FAC-1", room.Id, At(10), At(11)));
        InteractionInput[] arguments =
        [
            new() { Name = MaintenanceEnvironmentExtensions.EmailArgument, InputType = InputType.Text, Value = admin.User.Email },
            new() { Name = MaintenanceEnvironmentExtensions.PasswordArgument, InputType = InputType.SecretText, Value = admin.Password }
        ];

        //Act
        ExecuteCommandResult result = await thisApp.ExecuteResourceCommandAsync(
            AppHostResources.WebAPI, MaintenanceEnvironmentExtensions.ImportCommandName, arguments, cancellationToken
        );

        //Assert
        await Assert.That(result.Success).IsTrue().Because(result.Message ?? "");
        MaintenanceWindowEntity[] stored = await GetStoredWindowsAsync(cancellationToken);
        await Assert.That(stored.Select(w => w.ExternalId)).IsEquivalentTo(["FAC-1"]);
    }

    private async ValueTask<(AdminSeeder.Admin Admin, RoomEntity Room)> ArrangeAsync(CancellationToken cancellationToken)
    {
        await thisApp.ResetAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(isFree: true, cancellationToken);
        AdminSeeder.Admin admin = await thisApp.AddAdminAsync(cancellationToken);
        return (admin, room);
    }

    private static async ValueTask<ImportMaintenanceResponse> ImportShouldSucceedAsync(AdminSeeder.Admin admin, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await admin.HttpClient.PostAsync(ImportMaintenanceEndpoint.UrlPath, content: null, cancellationToken);
        await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ImportMaintenanceResponse>(cancellationToken))!;
    }

    private async ValueTask<MaintenanceWindowEntity[]> GetStoredWindowsAsync(CancellationToken cancellationToken)
    {
        return await thisApp.ExecuteDbContextAsync(async db =>
            await db.MaintenanceWindows.AsNoTracking().OrderBy(w => w.ExternalId).ToArrayAsync(cancellationToken));
    }

    /// <summary>The stored windows are exactly <paramref name="before"/>, and the window still refuses bookings.</summary>
    private async ValueTask ShouldKeepScheduleAsync(MaintenanceWindowEntity[] before, RoomEntity room, CancellationToken cancellationToken)
    {
        MaintenanceWindowEntity[] after = await GetStoredWindowsAsync(cancellationToken);
        await Assert.That(after.Select(Describe)).IsEquivalentTo(before.Select(Describe));
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        using HttpResponseMessage booking = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id, At(10, 30), At(10, 45)), cancellationToken);
        await ShouldBeProblemAsync(booking, HttpStatusCode.Conflict, BookingErrors.BookingRoomUnderMaintenanceErrorCode);

        static string Describe(MaintenanceWindowEntity window)
        {
            return $"{window.Id} {window.ExternalId} {window.RoomId} {window.StartTime:O} {window.EndTime:O} {window.ImportedAt:O}";
        }
    }

    private async ValueTask<BookingEntity> AddBookingAsync(
        RoomEntity room,
        UserEntity user,
        DateTimeOffset start,
        DateTimeOffset end,
        BookingPaymentState paymentState,
        CancellationToken cancellationToken,
        bool cancelled = false
    )
    {
        DateTime? expiresAt = paymentState == BookingPaymentState.PendingPayment ? TestBookings.ActivePaymentExpiresAt : null;
        return await thisApp.AddBookingAsync(TestBookings.Create(room.Id, user.Id, start, end, paymentState, expiresAt, cancelled), cancellationToken);
    }

    private static async ValueTask ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        await response.ShouldHaveStatusAsync(status);
        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        await Assert.That(problem?.Title).IsEqualTo(code);
    }
}
