using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OnRecord.Application.Telemetry;
using OnRecord.ServiceDefaults;

namespace OnRecord.ServiceDefaults.Tests;

public sealed class ServiceDefaultsTests
{
    [Fact]
    public void Telemetry_source_name_matches_application_telemetry()
    {
        Assert.Equal(OnRecordTelemetry.Name, Extensions.TelemetrySourceName);
        Assert.Equal("Experimental.Microsoft.Extensions.AI", Extensions.AiClientExperimentalSourceName);
        Assert.Equal("Microsoft.Extensions.AI", Extensions.AiClientSourceName);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Maps_plain_text_health_and_alive_probes_in_all_environments(string environment)
    {
        await using var app = CreateTestApp(environment);
        await app.StartAsync();
        using var client = app.GetTestClient();

        var health = await client.GetAsync("/health");
        var alive = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("Healthy", await alive.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Alive_stays_healthy_when_a_readiness_check_fails()
    {
        await using var app = CreateTestApp(
            "Production",
            configureServices: services => services.AddHealthChecks()
                .AddCheck("dependency", () => HealthCheckResult.Unhealthy("internal connection details")));
        await app.StartAsync();
        using var client = app.GetTestClient();

        var alive = await client.GetAsync("/alive");
        var health = await client.GetAsync("/health");
        var healthBody = await health.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("Healthy", await alive.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
        Assert.Equal("Unhealthy", healthBody);
        Assert.DoesNotContain("internal connection details", healthBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Starts_cleanly_with_optional_otlp_and_azure_monitor_configuration()
    {
        var settings = new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317",
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/",
            ["APPLICATIONINSIGHTS_AUTHENTICATION_STRING"] = "Authorization=AAD;ClientId=11111111-2222-3333-4444-555555555555",
        };

        await using var app = CreateTestApp("Production", settings);
        await app.StartAsync();
        using var client = app.GetTestClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static WebApplication CreateTestApp(
        string environment,
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        if (settings is not null)
        {
            builder.Configuration.AddInMemoryCollection(settings);
        }

        builder.AddServiceDefaults();
        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.MapDefaultEndpoints();
        return app;
    }
}

