using OpenTelemetry;
using OpenTelemetry.Trace;
using OpenTelemetry.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

#pragma warning disable IDE0130
namespace Microsoft.Extensions.Hosting;
#pragma warning restore IDE0130

public static class Extensions
{
    private const string HealthEndpointPath = "/health";
    private const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });
        return builder;
    }
    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });
        builder.Services.AddOpenTelemetry().WithMetrics(metrics =>
        {
            metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation();
        }).WithTracing(tracing =>
        {
            tracing.AddSource(builder.Environment.ApplicationName).AddAspNetCoreInstrumentation(tracing =>
            {
                tracing.Filter = static bool(HttpContext context) =>
                {
                    bool isHealthEndpoint = context.Request.Path.StartsWithSegments(HealthEndpointPath);
                    bool isAlivenessEndpoint = context.Request.Path.StartsWithSegments(AlivenessEndpointPath);
                    return !isHealthEndpoint && !isAlivenessEndpoint;
                };
            }).AddHttpClientInstrumentation();
        });
        builder.AddOpenTelemetryExporters();
        return builder;
    }
    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        bool useOtlpExporter = !string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        if(useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }
        return builder;
    }
    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);
        return builder;
    }
    /// <summary>
    /// HTTPS redirection for everything but the health endpoints. The AppHost probes <c>/health</c> on the plain HTTP endpoint;
    /// a redirect would send the probe to the HTTPS proxy and the instance would never count as healthy.
    /// </summary>
    public static WebApplication UseHttpsRedirectionExceptHealthChecks(this WebApplication app)
    {
        app.UseWhen(
            static bool (HttpContext context) => !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                                                 && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath),
            static void (IApplicationBuilder branch) => branch.UseHttpsRedirection()
        );
        return app;
    }
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        //Testing needs /health too: the AppHost starts a second Web API only once the first one answers it (see AppHost.cs).
        if(app.Environment.IsDevelopment() || app.Environment.IsEnvironment(RoomBooking.ServiceDefaults.Environments2.Testing))
        {
            app.MapHealthChecks(HealthEndpointPath);
            app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
            {
                Predicate = static bool(HealthCheckRegistration r) =>
                {
                    return r.Tags.Contains("live");
                }
            });
        }
        return app;
    }
}