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
IResourceBuilder<DotnetProjectResource> webapi = builder.AddDotnetProject(AppHostResources.WebAPI, "../RoomBooking.WebAPI");
IResourceBuilder<DotnetProjectResource> paymentSimulator = builder.AddDotnetProject(AppHostResources.PaymentSimulator, "../RoomBooking.PaymentSimulator");
IResourceBuilder<ParameterResource> paymentWebhookSecret = builder.AddParameter(
    AppHostResources.PaymentWebhookSecret,
    new GenerateParameterDefault { MinLength = 32, Special = false },
    secret: true,
    persist: true
);

webapi.WithExternalHttpEndpoints();
webapi.WithReference(appdb).WaitFor(appdb);
webapi.WithReference(mailpit);
webapi.WithSmtpEnvironment(settings.Email.Smtp);
webapi.WithSupportEmailEnvironment(settings.Email.Support);
webapi.WithPaymentEnvironment(settings.Payment, paymentWebhookSecret, paymentSimulator);
webapi.WithExchangeRateEnvironment(settings.ExchangeRates);
webapi.WithAccountantEnvironment(builder, settings.Accountant);
webapi.WithAuthEnvironment(settings.Auth);
paymentSimulator.WithExternalHttpEndpoints();
paymentSimulator.WithScalar().WithSwagger().WithOpenApi();
webapi.WithScalar(true).WithSwagger(true).WithOpenApi(true);
await builder.Build().RunAsync();