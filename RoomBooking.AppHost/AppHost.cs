using Aspire.Hosting.Dotnet;
using RoomBooking.AppHost.Extensions;
using RoomBooking.AppHost.Settings;
using RoomBooking.ServiceDefaults;
using Arshid.Aspire.ApiDocs.Extensions;

IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);
AppHostSettings settings = AppHostSettings.FromConfiguration(builder.Configuration);

IResourceBuilder<SqlServerServerResource> sqlserver = builder.AddSqlServer(AppHostResources.SqlServer).WithLifetime(ContainerLifetime.Persistent);
IResourceBuilder<SqlServerDatabaseResource> appdb = sqlserver.AddDatabase(AppHostResources.AppDatabase);
IResourceBuilder<MailPitContainerResource> mailpit = builder.AddMailPit(
    AppHostResources.Mailpit,
    httpPort: settings.Mailpit.HttpPort,
    smtpPort: settings.Mailpit.SmtpPort
);
IResourceBuilder<DotnetProjectResource> webapi = builder.AddDotnetProject(AppHostResources.WebAPI, "..\\RoomBooking.WebAPI");

webapi.WithExternalHttpEndpoints();
webapi.WithReference(appdb).WaitFor(appdb);
webapi.WithReference(mailpit);
webapi.WithSmtpEnvironment(settings.Email.Smtp);
webapi.WithScalar(true).WithSwagger(true).WithOpenApi(true);
await builder.Build().RunAsync();