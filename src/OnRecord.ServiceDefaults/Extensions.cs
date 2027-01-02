using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace OnRecord.ServiceDefaults;

/// <summary>
/// Shared host wiring for OnRecord web hosts: vendor-neutral OpenTelemetry (OTLP by default, opt-in Azure Monitor),
/// container health probes (/health, /alive), service discovery and resilient IHttpClientFactory defaults.
/// Hosts that call these methods still run standalone with zero dependency on Aspire at runtime.
/// </summary>
public static class Extensions
{
    public const string TelemetrySourceName = "OnRecord";
    public const string AiClientExperimentalSourceName = "Experimental.Microsoft.Extensions.AI";
    public const string AiClientSourceName = "Microsoft.Extensions.AI";
    public const string HealthEndpointPath = "/health";
    public const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Never retry unsafe HTTP methods (such as POST) by default. Any future chat-model client built on
            // IHttpClientFactory must also configure its own timeouts or opt out of the default 10s attempt timeout
            // so long model calls are not cut off or retried outside AnswerVisitorQuestion's budget reservation.
            http.AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(TelemetrySourceName)
                    .AddMeter(AiClientExperimentalSourceName)
                    .AddMeter(AiClientSourceName);
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddSource(TelemetrySourceName)
                    .AddSource(AiClientExperimentalSourceName)
                    .AddSource(AiClientSourceName)
                    .AddAspNetCoreInstrumentation(options =>
                        // Keep probe traffic out of trace waterfalls.
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                            && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath))
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();
        return builder;
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        // Vendor-neutral OTLP exporter: lights up automatically when the Aspire dashboard or any OTLP collector sets
        // OTEL_EXPORTER_OTLP_ENDPOINT, and stays inactive when running standalone without a collector.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Opt-in Azure Monitor / Application Insights export when a connection string is configured. With
        // APPLICATIONINSIGHTS_AUTHENTICATION_STRING set, export signs in with a managed identity (Microsoft Entra), which
        // a resource with local authentication turned off requires.
        var appInsightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(appInsightsConnectionString))
        {
            var credential = AzureMonitorAuthentication.CreateCredential(
                builder.Configuration[AzureMonitorAuthentication.SettingName]);
            builder.Services.AddOpenTelemetry()
                .UseAzureMonitor(options =>
                {
                    options.ConnectionString = appInsightsConnectionString;
                    if (credential is not null)
                    {
                        options.Credential = credential;
                    }
                });
        }

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            // Liveness check: verifies the process is responsive without calling external dependencies.
            // Both hosts load and validate their knowledge folder synchronously at startup, so /health and /alive
            // report the same check until external stores (such as durable persistence) register readiness checks.
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    /// <summary>
    /// Maps plain-text readiness (<c>/health</c>) and liveness (<c>/alive</c>) probes for container orchestrators
    /// and the local Aspire dashboard. Neither endpoint returns internal diagnostic details or appears in OpenAPI.
    /// In a host with a sign-in they answer without one, as a probe can't sign in.
    /// </summary>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        // All registered checks must pass for the host to be considered ready to serve traffic.
        app.MapHealthChecks(HealthEndpointPath).AllowAnonymous().ExcludeFromDescription();

        // Only checks tagged "live" must pass for the process to be considered alive.
        app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("live"),
        }).AllowAnonymous().ExcludeFromDescription();

        return app;
    }
}
