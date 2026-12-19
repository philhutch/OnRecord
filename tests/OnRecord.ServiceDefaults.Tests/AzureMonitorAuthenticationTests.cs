using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OnRecord.ServiceDefaults;

namespace OnRecord.ServiceDefaults.Tests;

public class AzureMonitorAuthenticationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_setting_keeps_the_instrumentation_key(string? value)
    {
        Assert.Null(AzureMonitorAuthentication.CreateCredential(value));
    }

    [Theory]
    [InlineData("Authorization=AAD")]
    [InlineData("authorization=aad;")]
    [InlineData("Authorization=AAD;ClientId=11111111-2222-3333-4444-555555555555")]
    [InlineData(" ClientId = 11111111-2222-3333-4444-555555555555 ; Authorization = AAD ")]
    public void AAD_setting_uses_a_managed_identity(string value)
    {
        Assert.IsType<ManagedIdentityCredential>(AzureMonitorAuthentication.CreateCredential(value));
    }

    [Theory]
    [InlineData("Authorization=Key")]
    [InlineData("ClientId=11111111-2222-3333-4444-555555555555")]
    [InlineData("Authorization=AAD;ClientId=not-a-guid")]
    [InlineData("Authorization=AAD;ClientId=")]
    [InlineData("Authorization=AAD;Secret=x")]
    [InlineData("AAD")]
    [InlineData("Authorization=Key;Authorization=AAD")]
    [InlineData("Authorization=AAD;ClientId=not-a-guid;ClientId=11111111-2222-3333-4444-555555555555")]
    public void Invalid_setting_stops_startup_with_a_clear_message(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => AzureMonitorAuthentication.CreateCredential(value));
        Assert.Contains(AzureMonitorAuthentication.SettingName, error.Message);
    }

    [Fact]
    public void Invalid_setting_fails_the_host_build_when_azure_monitor_is_on()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/",
            [AzureMonitorAuthentication.SettingName] = "Authorization=Key",
        });

        Assert.Throws<InvalidOperationException>(() => builder.AddServiceDefaults());
    }

    [Fact]
    public void Setting_is_ignored_without_a_connection_string()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Override any connection string the test process inherits from its environment.
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = "",
            [AzureMonitorAuthentication.SettingName] = "Authorization=Key",
        });

        builder.AddServiceDefaults();
    }

    [Fact]
    public void AAD_setting_reaches_the_azure_monitor_options()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/",
            [AzureMonitorAuthentication.SettingName] = "Authorization=AAD;ClientId=11111111-2222-3333-4444-555555555555",
        });

        builder.AddServiceDefaults();
        using var app = builder.Build();

        var options = app.Services.GetRequiredService<IOptionsMonitor<AzureMonitorOptions>>().Get(Options.DefaultName);
        Assert.IsType<ManagedIdentityCredential>(options.Credential);
    }
}
