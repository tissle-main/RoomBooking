namespace RoomBooking.ServiceDefaults;

public static class AppHostResources
{
    public const string SqlServer = "roombooking-sqlserver";
    public const string AppDatabase = "appdb";
    public const string WebAPI = "roombooking-webapi";
    /// <summary>A second Web API process on the same database, started only when <c>WebApi:SecondInstance</c> is set (tests of concurrent requests).</summary>
    public const string WebAPI2 = "roombooking-webapi-2";
    public const string Mailpit = "roombooking-mailpit";
    public const string DbGate = "roombooking-dbgate";
    public const string PaymentSimulator = "roombooking-paymentsim";
    public const string PaymentWebhookSecret = "payment-webhook-secret";
    public const string AccountantPassword = "accountant-password";
    public const string AdminPassword = "admin-password";
    public const string Meilisearch = "roombooking-meilisearch";
    public const string MeilisearchMasterKey = "meilisearch-master-key";
    /// <summary>The facilities team's maintenance service; a WireMock.Net server in local runs and tests.</summary>
    public const string MaintenanceService = "roombooking-maintenance";
}