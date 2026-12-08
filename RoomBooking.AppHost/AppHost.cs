using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Extensions;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;
using Arshid.Aspire.ApiDocs.Extensions;

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);
AppHostSettings settings = AppHostSettings.FromConfiguration(builder.Configuration);

IResourceBuilder<SqlServerServerResource> sqlserver = builder.AddSqlServer(AppHostResources.SqlServer).WithLifetime(ContainerLifetime.Persistent);
IResourceBuilder<SqlServerDatabaseResource> appdb = sqlserver.AddDatabase(AppHostResources.AppDatabase, settings.Database.Name);
sqlserver.WithDbGate(dbGate => dbGate.WithLifetime(ContainerLifetime.Persistent), AppHostResources.DbGate);
IResourceBuilder<MailPitContainerResource> mailpit = builder.AddMailPit(
    AppHostResources.Mailpit,
    httpPort: settings.Mailpit.HttpPort,
    smtpPort: settings.Mailpit.SmtpPort
).WithLifetime(settings.Mailpit.Persistent ? ContainerLifetime.Persistent : ContainerLifetime.Session);
IResourceBuilder<MeilisearchResource> meilisearch = builder.AddRoomSearch(settings.Search);
IResourceBuilder<DotnetProjectResource> webapi = builder.AddDotnetProject(AppHostResources.WebAPI, "../RoomBooking.WebAPI");
IResourceBuilder<DotnetProjectResource> paymentSimulator = builder.AddDotnetProject(AppHostResources.PaymentSimulator, "../RoomBooking.PaymentSimulator");
IResourceBuilder<ParameterResource> paymentWebhookSecret = builder.AddParameter(
    AppHostResources.PaymentWebhookSecret,
    new GenerateParameterDefault { MinLength = 32, Special = false },
    secret: true,
    persist: true
);
IResourceBuilder<WireMockServerResource> maintenanceService = builder.AddMaintenanceService();

webapi.WithExternalHttpEndpoints();
ConfigureWebApi(webapi, receivesWebhooks: true);
paymentSimulator.WithExternalHttpEndpoints();
paymentSimulator.WithScalar().WithSwagger().WithOpenApi();
webapi.WithScalar(true).WithSwagger(true).WithOpenApi(true);

if(settings.WebApi.SecondInstance)
{
    //Same project, database and settings; only the ports differ. The launch profile gives the first instance 5024 (and 7128 for
    //https), so the second one gets the next ports. The Testing profile has no https endpoint, so that one is not created there.
    IResourceBuilder<DotnetProjectResource> webapi2 = builder.AddDotnetProject(AppHostResources.WebAPI2, "../RoomBooking.WebAPI");
    webapi2.WithEndpoint("http", endpoint => endpoint.Port = 5025);
    webapi2.WithEndpoint("https", endpoint => endpoint.Port = 7129, createIfNotExists: false);
    ConfigureWebApi(webapi2, receivesWebhooks: false);
    //Both instances migrate and seed the database at startup. The first answers /health only after that (it listens once seeding
    //is done), so the second one does not race it.
    webapi.WithHttpHealthCheck("/health");
    webapi2.WaitFor(webapi);
}

await builder.Build().RunAsync();

void ConfigureWebApi(IResourceBuilder<DotnetProjectResource> api, bool receivesWebhooks)
{
    api.WithReference(appdb).WaitFor(appdb);
    api.WithReference(mailpit);
    api.WithSmtpEnvironment(settings.Email.Smtp);
    api.WithSupportEmailEnvironment(settings.Email.Support);
    api.WithPaymentEnvironment(settings.Payment, paymentWebhookSecret, paymentSimulator, receivesWebhooks);
    api.WithExchangeRateEnvironment(settings.ExchangeRates);
    api.WithAccountantEnvironment(builder, settings.Accountant);
    api.WithAuthEnvironment(settings.Auth);
    api.WithAdminEnvironment(builder, settings.Admin);
    api.WithRoomSearch(builder, meilisearch, settings.Admin);
    api.WithMaintenanceEnvironment(builder, maintenanceService, settings.Maintenance, settings.Admin);
}
