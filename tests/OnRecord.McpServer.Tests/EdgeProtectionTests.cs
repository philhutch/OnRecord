using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace OnRecord.McpServer.Tests;

public sealed class EdgeProtectionTests
{
    private const string ToolsListPayload = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";
    private const string GetProfilePayload = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_profile","arguments":{}}}""";

    [Fact]
    public async Task Match_requirements_honors_a_configured_cap()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new() { ["Mcp:MaxRequirements"] = "2" });
        await using var client = await server.ConnectAsync();

        var tools = await client.ListToolsAsync();
        var matchSchema = tools.Single(t => t.Name == "match_requirements").ProtocolTool.InputSchema;
        Assert.Equal(2, matchSchema.GetProperty("properties").GetProperty("requirements").GetProperty("maxItems").GetInt32());

        var ok = await client.CallToolAsync("match_requirements", new Dictionary<string, object?>
        {
            ["requirements"] = new[] { "C#", "Azure" },
        });
        Assert.NotEqual(true, ok.IsError);

        var over = await client.CallToolAsync("match_requirements", new Dictionary<string, object?>
        {
            ["requirements"] = new[] { "C#", "Azure", "SQL" },
        });
        Assert.True(over.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(over.Content)).Text;
        Assert.Contains("at most 2", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_burst_from_one_client_gets_429_while_probes_stay_available()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new() { ["Mcp:RateLimits:PerClientPerMinute"] = "1" });
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http)).StatusCode);
        var second = await PostMcpAsync(http);

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.True(second.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var body = await JsonDocument.ParseAsync(await second.Content.ReadAsStreamAsync());
        Assert.Equal("2.0", body.RootElement.GetProperty("jsonrpc").GetString());
        Assert.Equal(-32000, body.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(EdgeProtection.TooManyRequestsMessage, body.RootElement.GetProperty("error").GetProperty("message").GetString());

        // Health probes and the root banner aren't rate-limited.
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/alive")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task The_all_clients_limit_caps_traffic_across_different_addresses()
    {
        using var server = new RecordToolsTests.ExampleServer(
            settings: new()
            {
                ["Mcp:RateLimits:PerClientPerMinute"] = "0",
                ["Mcp:RateLimits:AllClientsPerMinute"] = "1",
            },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "203.0.113.10")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, remote: "203.0.113.11")).StatusCode);
    }

    [Fact]
    public async Task Concurrency_limit_returns_429_and_keeps_per_minute_allowance()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateFirst = 1;

        using var server = new RecordToolsTests.ExampleServer(
            settings: new()
            {
                ["Mcp:RateLimits:MaxConcurrent"] = "1",
                ["Mcp:RateLimits:PerClientPerMinute"] = "2",
            },
            configureServices: services => services.PostConfigure<McpServerOptions>(options =>
                options.Filters.Request.CallToolFilters.Add(next => async (context, cancellationToken) =>
                {
                    if (Interlocked.Exchange(ref gateFirst, 0) == 1)
                    {
                        entered.TrySetResult();
                        await release.Task.WaitAsync(cancellationToken);
                    }

                    return await next(context, cancellationToken);
                })));
        var http = server.CreateClient();

        var first = PostMcpAsync(http, payload: GetProfilePayload);
        HttpResponseMessage busy;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            busy = await PostMcpAsync(http, payload: GetProfilePayload);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), busy.Headers.RetryAfter?.Delta);
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);

        // Concurrency runs before per-client, so the busy request didn't consume one of the two per-minute permits.
        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, payload: GetProfilePayload)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, payload: GetProfilePayload)).StatusCode);
    }

    [Fact]
    public async Task Setting_all_rate_limits_to_zero_disables_rate_limiting()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new()
        {
            ["Mcp:RateLimits:PerClientPerMinute"] = "0",
            ["Mcp:RateLimits:AllClientsPerMinute"] = "0",
            ["Mcp:RateLimits:MaxConcurrent"] = "0",
        });
        var http = server.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http)).StatusCode);
        }
    }

    [Fact]
    public async Task Reads_the_client_from_a_configured_header_only_when_a_trusted_proxy_sent_it()
    {
        using var server = new RecordToolsTests.ExampleServer(
            settings: new()
            {
                ["Mcp:RateLimits:PerClientPerMinute"] = "1",
                ["Mcp:Proxy:TrustedProxies:0"] = "10.0.0.0/24",
                ["Mcp:Proxy:ForwardedForHeader"] = "X-Client-IP",
            },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "10.0.0.1", ("X-Client-IP", "203.0.113.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, remote: "10.0.0.2", ("X-Client-IP", "203.0.113.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "10.0.0.1", ("X-Client-IP", "203.0.113.6"))).StatusCode);

        // Untrusted proxy: the header is ignored and the connection's own address counts.
        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "198.51.100.9", ("X-Client-IP", "203.0.113.7"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, remote: "198.51.100.9", ("X-Client-IP", "203.0.113.8"))).StatusCode);
    }

    [Fact]
    public async Task Reads_the_client_through_two_proxies_when_the_forward_limit_is_two()
    {
        using var server = new RecordToolsTests.ExampleServer(
            settings: new()
            {
                ["Mcp:RateLimits:PerClientPerMinute"] = "1",
                ["Mcp:Proxy:TrustedProxies:0"] = "0.0.0.0/0",
                ["Mcp:Proxy:ForwardLimit"] = "2",
            },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.5, 192.0.2.1"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.5, 192.0.2.2"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.6, 192.0.2.1"))).StatusCode);
    }

    [Fact]
    public async Task Normalizes_ipv4_mapped_ipv6_addresses_to_the_same_client_bucket()
    {
        using var server = new RecordToolsTests.ExampleServer(
            settings: new() { ["Mcp:RateLimits:PerClientPerMinute"] = "1" },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http, remote: "203.0.113.5")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostMcpAsync(http, remote: "::ffff:203.0.113.5")).StatusCode);
    }

    [Fact]
    public async Task Rejects_requests_with_an_origin_header_when_no_origins_are_allowed()
    {
        using var server = new RecordToolsTests.ExampleServer();
        var http = server.CreateClient();

        // Non-browser MCP clients send no Origin header and continue to work.
        Assert.Equal(HttpStatusCode.OK, (await PostMcpAsync(http)).StatusCode);

        // Browser-originated requests to /mcp are rejected with 403 when Mcp:AllowedOrigins is empty.
        var post = await PostMcpAsync(http, headers: [("Origin", "https://inspector.example")]);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.False(post.Headers.Contains("Access-Control-Allow-Origin"));
        var body = await JsonDocument.ParseAsync(await post.Content.ReadAsStreamAsync());
        Assert.Equal("2.0", body.RootElement.GetProperty("jsonrpc").GetString());
        Assert.Equal(-32000, body.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(EdgeProtection.ForbiddenOriginMessage, body.RootElement.GetProperty("error").GetProperty("message").GetString());

        using var get = new HttpRequestMessage(HttpMethod.Get, "/mcp");
        get.Headers.Add("Origin", "https://inspector.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(get)).StatusCode);

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/mcp");
        preflight.Headers.Add("Origin", "https://inspector.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        var optionsResponse = await http.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.Forbidden, optionsResponse.StatusCode);
        Assert.False(optionsResponse.Headers.Contains("Access-Control-Allow-Origin"));

        // Health probes aren't MCP endpoints and ignore Origin.
        using var probe = new HttpRequestMessage(HttpMethod.Get, "/health");
        probe.Headers.Add("Origin", "https://inspector.example");
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(probe)).StatusCode);
    }

    [Fact]
    public async Task Cors_allows_configured_origin_and_mcp_headers_and_exposes_retry_after_on_429()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new()
        {
            ["Mcp:AllowedOrigins:0"] = "https://inspector.example",
            ["Mcp:RateLimits:PerClientPerMinute"] = "1",
        });
        var http = server.CreateClient();

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/mcp");
        preflight.Headers.Add("Origin", "https://inspector.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,accept,mcp-protocol-version,mcp-session-id,last-event-id,mcp-method,mcp-name");

        var preflightResponse = await http.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        Assert.Equal("https://inspector.example", Assert.Single(preflightResponse.Headers.GetValues("Access-Control-Allow-Origin")));
        var allowedHeaders = string.Join(",", preflightResponse.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant();
        foreach (var header in EdgeProtection.AllowedRequestHeaders)
        {
            Assert.Contains(header.ToLowerInvariant(), allowedHeaders, StringComparison.Ordinal);
        }

        // Preflight didn't consume the per-minute permit; a 2026-07-28 tools/call succeeds and exposes MCP headers.
        const string call2026 = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_profile","arguments":{},"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}""";
        var ok = await PostMcpAsync(
            http,
            payload: call2026,
            headers:
            [
                ("Origin", "https://inspector.example"),
                ("MCP-Protocol-Version", "2026-07-28"),
                ("Mcp-Method", "tools/call"),
                ("Mcp-Name", "get_profile"),
            ]);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("https://inspector.example", Assert.Single(ok.Headers.GetValues("Access-Control-Allow-Origin")));
        var exposed = string.Join(",", ok.Headers.GetValues("Access-Control-Expose-Headers")).ToLowerInvariant();
        Assert.Contains("retry-after", exposed, StringComparison.Ordinal);
        Assert.Contains("mcp-session-id", exposed, StringComparison.Ordinal);

        // Even a 429 carries CORS headers so a browser client can read the status and Retry-After.
        var limited = await PostMcpAsync(http, headers: [("Origin", "https://inspector.example")]);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("https://inspector.example", Assert.Single(limited.Headers.GetValues("Access-Control-Allow-Origin")));

        // An unlisted origin is rejected with 403 (both preflight and POST) with no CORS headers, and doesn't consume permits.
        using var disallowedPreflight = new HttpRequestMessage(HttpMethod.Options, "/mcp");
        disallowedPreflight.Headers.Add("Origin", "https://other.example");
        disallowedPreflight.Headers.Add("Access-Control-Request-Method", "POST");
        var disallowedOptions = await http.SendAsync(disallowedPreflight);
        Assert.Equal(HttpStatusCode.Forbidden, disallowedOptions.StatusCode);
        Assert.False(disallowedOptions.Headers.Contains("Access-Control-Allow-Origin"));

        var disallowedPost = await PostMcpAsync(http, headers: [("Origin", "https://other.example")]);
        Assert.Equal(HttpStatusCode.Forbidden, disallowedPost.StatusCode);
        Assert.False(disallowedPost.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cors_strips_trailing_slash_from_configured_origins()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new() { ["Mcp:AllowedOrigins:0"] = "https://inspector.example/" });
        var http = server.CreateClient();

        var response = await PostMcpAsync(http, headers: [("Origin", "https://inspector.example")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://inspector.example", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task Cors_normalizes_idn_and_ipv6_origins()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new()
        {
            ["Mcp:AllowedOrigins:0"] = "https://bücher.example",
            ["Mcp:AllowedOrigins:1"] = "http://[::1]:6274",
        });
        var http = server.CreateClient();

        var idn = await PostMcpAsync(http, headers: [("Origin", "https://xn--bcher-kva.example")]);
        Assert.Equal(HttpStatusCode.OK, idn.StatusCode);
        Assert.Equal("https://xn--bcher-kva.example", Assert.Single(idn.Headers.GetValues("Access-Control-Allow-Origin")));

        var ipv6 = await PostMcpAsync(http, headers: [("Origin", "http://[::1]:6274")]);
        Assert.Equal(HttpStatusCode.OK, ipv6.StatusCode);
        Assert.Equal("http://[::1]:6274", Assert.Single(ipv6.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task Cors_supports_wildcard_origin_and_still_rejects_malformed_origins()
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new() { ["Mcp:AllowedOrigins:0"] = "*" });
        var http = server.CreateClient();

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/mcp");
        preflight.Headers.Add("Origin", "https://any-client.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,mcp-protocol-version,mcp-method");
        var preflightResponse = await http.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        Assert.Equal("*", Assert.Single(preflightResponse.Headers.GetValues("Access-Control-Allow-Origin")));

        var response = await PostMcpAsync(http, headers: [("Origin", "https://any-client.example")]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("*", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));

        foreach (var badOrigin in new[] { "null", "not-a-url", "https://any-client.example/", "https://any-client.example/path", "javascript:alert(1)" })
        {
            var rejected = await PostMcpAsync(http, headers: [("Origin", badOrigin)]);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            Assert.False(rejected.Headers.Contains("Access-Control-Allow-Origin"));
        }

        // Multiple Origin headers are rejected even with wildcard allowed.
        var duplicate = await PostMcpAsync(http, headers: [("Origin", "https://a.example"), ("Origin", "https://b.example")]);
        Assert.Equal(HttpStatusCode.Forbidden, duplicate.StatusCode);
    }

    [Theory]
    [InlineData("Mcp:MaxRequirements", "0")]
    [InlineData("Mcp:MaxRequirements", "-1")]
    [InlineData("Mcp:AllowedOrigins:0", "not-an-origin")]
    [InlineData("Mcp:AllowedOrigins:0", "https://inspector.example/mcp")]
    [InlineData("Mcp:AllowedOrigins:0", "null")]
    [InlineData("Mcp:Proxy:ForwardLimit", "0")]
    [InlineData("Mcp:Proxy:ForwardedForHeader", " ")]
    [InlineData("Mcp:Proxy:TrustedProxies:0", "not-an-address")]
    [InlineData("Mcp:RateLimits:PerClientPerMinute", "-1")]
    [InlineData("Mcp:RateLimits:AllClientsPerMinute", "-1")]
    [InlineData("Mcp:RateLimits:MaxConcurrent", "-1")]
    public void Refuses_to_start_with_a_bad_setting(string key, string value)
    {
        using var server = new RecordToolsTests.ExampleServer(settings: new() { [key] = value });

        Assert.ThrowsAny<Exception>(() => server.CreateClient());
    }

    private static Task<HttpResponseMessage> PostMcpAsync(
        HttpClient http,
        string? remote = null,
        params (string Name, string Value)[] headers) =>
        PostMcpAsync(http, ToolsListPayload, remote, headers);

    private static Task<HttpResponseMessage> PostMcpAsync(
        HttpClient http,
        string payload,
        string? remote = null,
        params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (remote is not null)
        {
            request.Headers.Add(TestRemoteAddress.Header, remote);
        }

        foreach (var (name, value) in headers)
        {
            request.Headers.Add(name, value);
        }

        return http.SendAsync(request);
    }

    /// <summary>The test server has no real connection, so this sets the connection's address from a test header.</summary>
    private sealed class TestRemoteAddress : IStartupFilter
    {
        public const string Header = "X-Test-Remote";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, nextMiddleware) =>
            {
                if (http.Request.Headers.TryGetValue(Header, out var remote))
                {
                    http.Connection.RemoteIpAddress = IPAddress.Parse(remote.ToString());
                }

                return nextMiddleware(http);
            });
            next(app);
        };
    }
}
