using Respawn;
using Meilisearch;
using System.Data.Common;
using Projects;
using TUnit.Aspire;
using RoomBooking.Data;
using Microsoft.Data.SqlClient;
using RoomBooking.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using WireMock.Client;
using RoomBooking.IntegrationTests.Clients;
using Microsoft.Extensions.DependencyInjection;

namespace RoomBooking.IntegrationTests;

public sealed class AppFixture : AspireFixture<RoomBooking_AppHost>
{
    #region Instance
    private string ConnectionString { get; set; } = null!; //Init after InitializedAsync
    private DbContextOptions<AppDbContext> DbOptions { get; set; } = null!; //Init after InitializedAsync
    private Respawner Respawner { get; set; } = null!; //Init after InitializedAsync
    private Uri? WebBaseAddress { get; set; }
    private Uri? SecondWebBaseAddress { get; set; }
    public HttpClient HttpClient { get; private set; } = null!; //Init after InitializedAsync
    public HttpClient MailpitHttpClient { get; private set; } = null!; //Init after InitializedAsync
    public HttpClient PaymentSimulatorHttpClient { get; private set; } = null!; //Init after InitializedAsync
    /// <summary>The admin API of the WireMock.Net maintenance service; see <see cref="MaintenanceServiceClient"/>.</summary>
    public IWireMockAdminApi MaintenanceServiceAdmin { get; private set; } = null!; //Init after InitializedAsync

    /// <summary>
    /// A new client of one of the two Web API instances (0 or 1) that share the test database. Each client keeps its own
    /// <c>Authorization</c> header, so concurrent tests give every simulated user a client of their own. The caller disposes it.
    /// </summary>
    public HttpClient CreateWebApiHttpClient(int instance)
    {
        Uri? baseAddress = instance switch
        {
            0 => WebBaseAddress,
            1 => SecondWebBaseAddress,
            _ => throw new ArgumentOutOfRangeException(nameof(instance), instance, "There are two Web API instances: 0 and 1.")
        };
        return new HttpClient() { BaseAddress = baseAddress };
    }

    /// <summary>
    /// Restarts the Web API process and waits until it answers HTTP requests again. The database is kept.
    /// </summary>
    public async ValueTask RestartWebApiAsync(CancellationToken cancellationToken)
    {
        ResourceCommandService commands = base.App.Services.GetRequiredService<ResourceCommandService>();
        ExecuteCommandResult result = await commands.ExecuteCommandAsync(AppHostResources.WebAPI, KnownResourceCommands.RestartCommand, cancellationToken);
        if(!result.Success)
        {
            throw new InvalidOperationException($"Restarting '{AppHostResources.WebAPI}' failed: {result.Message}");
        }
        await base.App.ResourceNotifications.WaitForResourceAsync(AppHostResources.WebAPI, KnownResourceStates.Running, cancellationToken);
        await WaitForWebApiAsync(WebBaseAddress, AppHostResources.WebAPI, cancellationToken);
    }

    /// <summary>A client of the AppHost's Meilisearch, for tests that change the index behind the Web API's back.</summary>
    public async ValueTask<MeilisearchClient> CreateMeilisearchClientAsync(CancellationToken cancellationToken)
    {
        string connectionString = await base.GetConnectionStringAsync(AppHostResources.Meilisearch, cancellationToken)
            ?? throw new InvalidOperationException("Meilisearch has no connection string.");
        DbConnectionStringBuilder parts = new() { ConnectionString = connectionString };
        return new MeilisearchClient((string)parts["Endpoint"], (string)parts["MasterKey"]);
    }

    /// <summary>
    /// Stops or starts a resource of the AppHost, as the dashboard's buttons do (<see cref="KnownResourceCommands"/>), and waits until
    /// the resource reaches <paramref name="state"/>.
    /// </summary>
    public async ValueTask ExecuteResourceCommandAsync(string resourceName, string commandName, string state, CancellationToken cancellationToken)
    {
        ResourceCommandService commands = base.App.Services.GetRequiredService<ResourceCommandService>();
        ExecuteCommandResult result = await commands.ExecuteCommandAsync(resourceName, commandName, cancellationToken);
        if(!result.Success)
        {
            throw new InvalidOperationException($"Command '{commandName}' on '{resourceName}' failed: {result.Message}");
        }
        await base.App.ResourceNotifications.WaitForResourceAsync(resourceName, state, cancellationToken);
    }

    /// <summary>Runs a command of an AppHost resource, as the dashboard does, with the given arguments.</summary>
    public async ValueTask<ExecuteCommandResult> ExecuteResourceCommandAsync(
        string resourceName,
        string commandName,
        IReadOnlyList<InteractionInput> arguments,
        CancellationToken cancellationToken
    )
    {
        ResourceCommandService commands = base.App.Services.GetRequiredService<ResourceCommandService>();
        return await commands.ExecuteCommandAsync(resourceName, commandName, new InteractionInputCollection(arguments), cancellationToken);
    }

    /// <summary>
    /// Aspire reports the Web API as running before it has migrated and seeded the database.
    /// The API listens only after that, so the first HTTP answer means it is ready.
    /// </summary>
    private static async ValueTask WaitForWebApiAsync(Uri? baseAddress, string resourceName, CancellationToken cancellationToken)
    {
        using HttpClient probe = new() { BaseAddress = baseAddress };
        DateTime timeoutAt = DateTime.UtcNow.AddMinutes(2);
        string lastResult = "no response";
        while(true)
        {
            try
            {
                //An unsigned webhook call is anonymous; any answer that does not come from the proxy means the API is up.
                using HttpResponseMessage response = await probe.PostAsync("/api/payments/webhook", new StringContent(""), cancellationToken);
                lastResult = $"{(int)response.StatusCode} {response.StatusCode}";
                if((int)response.StatusCode is not (502 or 503 or 504))
                {
                    return;
                }
            }
            catch(HttpRequestException exception)
            {
                lastResult = exception.Message;
            }
            if(DateTime.UtcNow >= timeoutAt)
            {
                throw new TimeoutException($"'{resourceName}' did not respond. Last result: {lastResult}");
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
    }

    /// <summary>
    /// Options for another database <paramref name="database"/> on the same SQL Server, for tests that need a database of their own
    /// (for example, one migrated only to an older migration). The test creates and deletes it.
    /// </summary>
    public DbContextOptions<AppDbContext> CreateDbOptions(string database)
    {
        SqlConnectionStringBuilder builder = new(ConnectionString) { InitialCatalog = database };
        return new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(builder.ConnectionString).Options;
    }

    /// <summary>A context for running a handler in the test process, against the same database the Web API uses.</summary>
    public AppDbContext CreateDbContext()
    {
        return new AppDbContext(DbOptions);
    }
    public async ValueTask ExecuteDbContextAsync(Func<AppDbContext, ValueTask> func)
    {
        await using AppDbContext context = new(DbOptions);
        await func(context);
    }
    public async ValueTask<T> ExecuteDbContextAsync<T>(Func<AppDbContext, ValueTask<T>> func)
    {
        await using AppDbContext context = new(DbOptions);
        return await func(context);
    }
    public async ValueTask ResetAsync(CancellationToken cancellationToken)
    {
        HttpClient?.Dispose();
        HttpClient = new HttpClient()
        {
            BaseAddress = WebBaseAddress
        };

        await using SqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await Respawner.ResetAsync(connection);

        //Tests run their own Mailpit (see appsettings.Testing.json), so deleting every message is safe.
        using HttpResponseMessage response = await MailpitHttpClient.DeleteAsync("/api/v1/messages", cancellationToken);
        response.EnsureSuccessStatusCode();

        //Tests that change the maintenance service's answer leave the static mapping in place for the next test.
        await this.ResetMaintenanceResponseAsync(cancellationToken);
    }
    #endregion

    #region Base
    protected override TimeSpan ResourceTimeout
    {
        get => TimeSpan.FromMinutes(10);
    }
    protected override AspireFixtureOptions Options
    {
        get => field ??= new AspireFixtureOptions()
        {
            ForwardResourceLogs = true
        };
    }

    /// <summary>The database console is only for manual work; tests should not wait for its container.</summary>
    protected override IEnumerable<string> ResourcesToRemove()
    {
        return [AppHostResources.DbGate];
    }

    public override async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("DOTNET_LAUNCH_PROFILE", Environments2.Testing);
        //The launch profile alone does not change the AppHost's environment, so appsettings.Testing.json would not load.
        Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", Environments2.Testing);
        await base.InitializeAsync();

        WebBaseAddress = base.CreateHttpClient(AppHostResources.WebAPI).BaseAddress;
        //appsettings.Testing.json of the AppHost starts a second instance on the same database (WebApi:SecondInstance).
        SecondWebBaseAddress = base.CreateHttpClient(AppHostResources.WebAPI2).BaseAddress;
        HttpClient = new HttpClient()
        {
            BaseAddress = WebBaseAddress
        };
        MailpitHttpClient = base.CreateHttpClient(AppHostResources.Mailpit);
        PaymentSimulatorHttpClient = base.CreateHttpClient(AppHostResources.PaymentSimulator);
        MaintenanceServiceAdmin = base.App.CreateWireMockAdminClient(AppHostResources.MaintenanceService);
        await WaitForWebApiAsync(WebBaseAddress, AppHostResources.WebAPI, base.RunCancellationToken);
        await WaitForWebApiAsync(SecondWebBaseAddress, AppHostResources.WebAPI2, base.RunCancellationToken);

        ConnectionString = await base.GetConnectionStringAsync(AppHostResources.AppDatabase) ?? throw new NullReferenceException("ConnectionString is null");
        DbOptions = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options;
        await ExecuteDbContextAsync(async db =>
        {
            await db.Database.MigrateAsync(base.RunCancellationToken);
        });

        await using SqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(base.RunCancellationToken);
        Respawner = await Respawner.CreateAsync(connection, new RespawnerOptions()
        {
            DbAdapter = DbAdapter.SqlServer,
            //Roles are created by migrations (RoleEntityConfiguration) like the schema itself, so a reset keeps them.
            TablesToIgnore = [
                "__EFMigrationsHistory",
                "AspNetRoles"
            ]
        });
    }
    public override async ValueTask DisposeAsync()
    {
        await ResetAsync(base.RunCancellationToken);
        MailpitHttpClient.Dispose();
        PaymentSimulatorHttpClient.Dispose();
        await base.DisposeAsync();
    }
    #endregion
}