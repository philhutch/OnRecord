using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Google.GenAI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.ServiceDefaults;
using MeaiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using MeaiChatOptions = Microsoft.Extensions.AI.ChatOptions;
using MeaiChatRole = Microsoft.Extensions.AI.ChatRole;
using MeaiTextContent = Microsoft.Extensions.AI.TextContent;
using TextContent = OnRecord.Application.Chat.TextContent;
using ToolCallContent = OnRecord.Application.Chat.ToolCallContent;
using ToolResultContent = OnRecord.Application.Chat.ToolResultContent;

namespace OnRecord.ChatApi.Tests;

/// <summary>Posts to /chat on the real host, with the example person and a scripted model in place of Claude.</summary>
public sealed class ChatEndpointTests : IDisposable
{
    private readonly ExampleServer _server = new();

    public void Dispose() => _server.Dispose();

    [Fact]
    public async Task Answers_from_the_record_and_returns_a_conversation_id()
    {
        _server.Model.Enqueue(new ChatModelReply(
            [
                new ToolCallContent("c0", "check_question", JsonSerializer.SerializeToElement(new { question = "Has Jordan used Azure SQL?", visitorLanguage = "en" })),
                new ToolCallContent("c1", "find_evidence", JsonSerializer.SerializeToElement(new { skill = "Azure SQL" })),
            ],
            ChatStopReason.ToolCalls,
            new ChatUsage(10, 5)));
        _server.Model.Enqueue(Say("Yes, in the order platform migration.\n>> What did the migration involve?"));

        var response = await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "Has Jordan used Azure SQL?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Yes, in the order platform migration.", body.GetProperty("answer").GetString());
        Assert.Equal("What did the migration involve?", body.GetProperty("suggestions")[0].GetString());
        Assert.Equal("Answered", body.GetProperty("outcome").GetString());
        Assert.Equal("en", body.GetProperty("language").GetString());
        Assert.True(ConversationId.TryParse(body.GetProperty("conversationId").GetString(), out _));

        // The project the answer names comes back as a source, linked by its resume page anchor.
        var source = Assert.Single(body.GetProperty("sources").EnumerateArray());
        Assert.Equal("project", source.GetProperty("kind").GetString());
        Assert.Equal("Live migration of the order platform to Azure SQL", source.GetProperty("title").GetString());
        Assert.Equal("project-order-platform-migration", source.GetProperty("anchor").GetString());
        Assert.False(source.TryGetProperty("id", out _));

        // The tool ran against the example person's record.
        var toolResult = _server.Model.Requests[1].Messages[^1].Content.OfType<ToolResultContent>().Single(r => r.CallId == "c1");
        Assert.Contains("migration", toolResult.Result);
    }

    [Fact]
    public async Task Keeps_the_conversation_when_the_id_is_sent_back()
    {
        _server.Model.Enqueue(Say("Jordan is a Senior Developer at Contoso."));
        _server.Model.Enqueue(Say("Jordan was a Developer at Fabrikam."));
        var http = _server.CreateClient();

        var first = await (await http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?" })).Content.ReadFromJsonAsync<JsonElement>();
        var id = first.GetProperty("conversationId").GetString();
        var second = await (await http.PostAsJsonAsync("/chat", new { message = "And before?", conversationId = id })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(id, second.GetProperty("conversationId").GetString());
        Assert.Equal(3, _server.Model.Requests[1].Messages.Count);
    }

    [Fact]
    public async Task A_blank_question_is_a_bad_request()
    {
        var response = await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_server.Model.Requests);
    }

    [Fact]
    public async Task Too_many_questions_get_429()
    {
        for (var i = 0; i < 3; i++)
        {
            _server.Model.Enqueue(Say("Hello."));
        }

        var http = _server.CreateClient();
        await http.PostAsJsonAsync("/chat", new { message = "One" });
        await http.PostAsJsonAsync("/chat", new { message = "Two" });
        var third = await http.PostAsJsonAsync("/chat", new { message = "Three" });

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        var body = await third.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("LimitReached", body.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task A_failing_model_gets_503_with_a_polite_answer()
    {
        _server.Model.Fail = true;

        var response = await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "What does Jordan do?" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ChatEndpoint.UnavailableAnswer, body.GetProperty("answer").GetString());
        Assert.Equal("Unavailable", body.GetProperty("outcome").GetString());
        Assert.Equal("en", body.GetProperty("language").GetString());
    }

    [Fact]
    public async Task Returns_the_translated_language_tag_for_a_cross_language_answer()
    {
        _server.Model.Enqueue(new ChatModelReply(
            [
                new ToolCallContent("c0", "check_question", JsonSerializer.SerializeToElement(new { question = "Has Jordan used Azure SQL?", visitorLanguage = "fr" })),
                new ToolCallContent("c1", "find_evidence", JsonSerializer.SerializeToElement(new { skill = "Azure SQL" })),
            ],
            ChatStopReason.ToolCalls,
            new ChatUsage(10, 5)));
        _server.Model.Enqueue(Say("Yes, in the order platform migration."));
        _server.Model.Enqueue(new ChatModelReply(
            [new ToolCallContent("t1", "deliver_translation", JsonSerializer.SerializeToElement(new { in_record_language = true, answer = "Oui, dans la migration de la plateforme de commandes." }))],
            ChatStopReason.ToolCalls,
            new ChatUsage(10, 10)));

        var response = await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "Jordan a-t-il utilisé Azure SQL ?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Oui, dans la migration de la plateforme de commandes.", body.GetProperty("answer").GetString());
        Assert.Equal("fr", body.GetProperty("language").GetString());
        Assert.Single(body.GetProperty("sources").EnumerateArray());
    }

    [Fact]
    public async Task A_greeting_gets_the_approved_reply_even_when_the_model_is_down()
    {
        _server.Model.Fail = true;

        var response = await _server.CreateClient().PostAsJsonAsync("/chat", new { message = "Hi!" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SmallTalk", body.GetProperty("outcome").GetString());
        Assert.StartsWith("Hi! Ask me anything about Jordan", body.GetProperty("answer").GetString(), StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("conversationId").GetString()));
    }

    [Fact]
    public async Task Limits_survive_a_restart_with_the_default_sqlite_store_and_a_client_key_secret()
    {
        var settings = new Dictionary<string, string>
        {
            ["Chat:Store:Sqlite:Path"] = Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".db"),
            ["Chat:ClientKeySecret"] = new string('k', ClientKeys.MinSecretLength),
        };

        using (var first = new ExampleServer(settings: settings))
        {
            first.Model.Enqueue(Say("Hello."));
            first.Model.Enqueue(Say("Hello."));
            var http = first.CreateClient();
            Assert.IsType<OnRecord.Infrastructure.Chat.Sqlite.SqliteUsageGuard>(first.Services.GetRequiredService<IUsageGuard>());
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/chat", new { message = "One" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/chat", new { message = "Two" })).StatusCode);
        }

        using var restarted = new ExampleServer(settings: settings);
        restarted.Model.Enqueue(Say("Hello."));
        var third = await restarted.CreateClient().PostAsJsonAsync("/chat", new { message = "Three" });

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Cleanup_runs_every_store_once()
    {
        using var server = new ExampleServer();
        server.CreateClient();

        Assert.Equal(0, await ChatStores.PurgeExpiredAsync(server.Services));
        Assert.Equal(3, server.Services.GetServices<OnRecord.Infrastructure.Chat.Storage.IStoreMaintenance>().Count());
    }

    [Fact]
    public void The_memory_store_keeps_nothing_on_disk()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:Store:Provider"] = "memory" });
        server.CreateClient();

        Assert.IsType<OnRecord.Infrastructure.Chat.InMemoryUsageGuard>(server.Services.GetRequiredService<IUsageGuard>());
        Assert.Empty(server.Services.GetServices<OnRecord.Infrastructure.Chat.Storage.IStoreMaintenance>());
        Assert.False(File.Exists(server.SqlitePath));
    }

    [Theory]
    [InlineData("Chat:Store:Provider", "bogus")]
    [InlineData("Chat:ClientKeySecret", "too-short")]
    [InlineData("Chat:Limits:ReservationTimeoutMinutes", "0")]
    public void Refuses_to_start_with_a_bad_store_setting(string key, string value)
    {
        using var server = new ExampleServer(settings: new() { [key] = value });

        Assert.ThrowsAny<Exception>(() => server.CreateClient());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("                                ", false)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    public void Treats_a_blank_client_key_secret_as_unset(string? secret, bool stable)
    {
        Assert.Equal(stable, new ClientKeys(secret).IsStable);
    }

    [Fact]
    public async Task A_burst_from_one_visitor_gets_429_before_the_model_is_called()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:RateLimits:PerClientPerMinute"] = "1" });
        server.Model.Enqueue(Say("Hello."));
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/chat", new { message = "One" })).StatusCode);
        var second = await http.PostAsJsonAsync("/chat", new { message = "Two" });

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.True(second.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("LimitReached", body.GetProperty("outcome").GetString());
        Assert.Equal(EdgeProtection.TooManyRequestsAnswer, body.GetProperty("answer").GetString());
        Assert.Single(server.Model.Requests);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health")).StatusCode); // probes aren't limited
    }

    [Fact]
    public async Task The_concurrency_limit_also_says_when_to_retry()
    {
        var model = new GatedModel();
        using var server = new ExampleServer(
            settings: new() { ["Chat:RateLimits:MaxConcurrent"] = "1", ["Chat:RateLimits:PerClientPerMinute"] = "0" },
            configureServices: services => services.AddSingleton<IChatModel>(model));
        var http = server.CreateClient();

        var first = http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?" });
        HttpResponseMessage second;
        try
        {
            await model.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = await http.PostAsJsonAsync("/chat", new { message = "And before?" });
        }
        finally
        {
            model.Release.TrySetResult();
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), second.Headers.RetryAfter?.Delta);
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
    }

    [Fact]
    public async Task A_request_turned_away_for_concurrency_keeps_the_visitors_per_minute_allowance()
    {
        var model = new GatedModel();
        using var server = new ExampleServer(
            settings: new() { ["Chat:RateLimits:MaxConcurrent"] = "1", ["Chat:RateLimits:PerClientPerMinute"] = "2" },
            configureServices: services => services.AddSingleton<IChatModel>(model));
        var http = server.CreateClient();

        var first = http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?" });
        HttpResponseMessage busy;
        try
        {
            await model.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            busy = await http.PostAsJsonAsync("/chat", new { message = "And before?" });
        }
        finally
        {
            model.Release.TrySetResult();
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        // The concurrency check runs first, so the busy request didn't use up one of the two per-minute permits.
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/chat", new { message = "And before?" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.PostAsJsonAsync("/chat", new { message = "Anything else?" })).StatusCode);
    }

    /// <summary>Holds the first model call open until released, to fill the concurrency limit.</summary>
    private sealed class GatedModel : IChatModel
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int MaxOutputTokens => 100;

        public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return Say("Jordan works at Contoso.");
        }
    }

    [Fact]
    public async Task Reads_the_visitor_from_a_configured_header_only_when_a_trusted_proxy_sent_it()
    {
        using var server = new ExampleServer(
            settings: new()
            {
                ["Chat:RateLimits:PerClientPerMinute"] = "1",
                ["Chat:Limits:QuestionsPerClientPerHour"] = "100",
                ["Chat:Proxy:TrustedProxies:0"] = "10.0.0.0/24",
                ["Chat:Proxy:ForwardedForHeader"] = "X-Client-IP",
            },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await Hi(http, remote: "10.0.0.1", ("X-Client-IP", "203.0.113.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Hi(http, remote: "10.0.0.2", ("X-Client-IP", "203.0.113.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hi(http, remote: "10.0.0.1", ("X-Client-IP", "203.0.113.6"))).StatusCode);

        // Not a trusted proxy: the header is ignored and the connection's own address counts.
        Assert.Equal(HttpStatusCode.OK, (await Hi(http, remote: "198.51.100.9", ("X-Client-IP", "203.0.113.7"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Hi(http, remote: "198.51.100.9", ("X-Client-IP", "203.0.113.8"))).StatusCode);
    }

    [Fact]
    public async Task Reads_the_visitor_through_two_proxies_when_the_forward_limit_is_two()
    {
        using var server = new ExampleServer(
            settings: new()
            {
                ["Chat:RateLimits:PerClientPerMinute"] = "1",
                ["Chat:Limits:QuestionsPerClientPerHour"] = "100",
                ["Chat:Proxy:TrustedProxies:0"] = "0.0.0.0/0",
                ["Chat:Proxy:ForwardLimit"] = "2",
            },
            configureServices: services => services.AddSingleton<IStartupFilter, TestRemoteAddress>());
        var http = server.CreateClient();

        // The edge adds the visitor, the platform ingress adds the edge server; each request may use a different edge.
        Assert.Equal(HttpStatusCode.OK, (await Hi(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.5, 192.0.2.1"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Hi(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.5, 192.0.2.2"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Hi(http, remote: "10.0.0.1", ("X-Forwarded-For", "203.0.113.6, 192.0.2.1"))).StatusCode);
    }

    [Fact]
    public async Task Cors_lets_a_browser_send_the_session_token_header()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:AllowedOrigins:0"] = "https://jordan.example" });
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/chat");
        preflight.Headers.Add("Origin", "https://jordan.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type," + ChatHeaders.SessionToken.ToLowerInvariant());

        var response = await server.CreateClient().SendAsync(preflight);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Headers", out var allowed));
        Assert.Contains(ChatHeaders.SessionToken.ToLowerInvariant(), string.Join(",", allowed).ToLowerInvariant(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Chat:Proxy:ForwardLimit", "0")]
    [InlineData("Chat:Proxy:TrustedProxies:0", "not-an-address")]
    [InlineData("Chat:RateLimits:PerClientPerMinute", "-1")]
    public void Refuses_to_start_with_a_bad_proxy_or_rate_limit_setting(string key, string value)
    {
        using var server = new ExampleServer(settings: new() { [key] = value });

        Assert.ThrowsAny<Exception>(() => server.CreateClient());
    }

    private static Task<HttpResponseMessage> Hi(HttpClient http, string remote, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/chat") { Content = JsonContent.Create(new { message = "Hi!" }) };
        request.Headers.Add(TestRemoteAddress.Header, remote);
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

    [Fact]
    public async Task With_the_human_check_on_a_question_needs_a_session_token_from_a_solved_puzzle()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:HumanCheck:Provider"] = "altcha", ["Chat:HumanCheck:MaxNumber"] = "2000" });
        server.Model.Enqueue(Say("Jordan works at Contoso."));
        var http = server.CreateClient();

        var refused = await http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?" });
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HumanCheckEndpoints.Scheme, refused.Headers.WwwAuthenticate.ToString());
        Assert.Empty(server.Model.Requests);

        var puzzle = await http.GetFromJsonAsync<JsonElement>("/chat/challenge");
        var solution = OnRecord.Infrastructure.HumanCheck.AltchaHumanCheck.Solve(new HumanChallenge(
            puzzle.GetProperty("algorithm").GetString()!,
            puzzle.GetProperty("challenge").GetString()!,
            puzzle.GetProperty("salt").GetString()!,
            puzzle.GetProperty("signature").GetString()!,
            puzzle.GetProperty("maxnumber").GetInt64()));
        var session = await http.PostAsJsonAsync("/chat/session", new { solution });
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var token = (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

        using var ask = new HttpRequestMessage(HttpMethod.Post, "/chat") { Content = JsonContent.Create(new { message = "Where does Jordan work?" }) };
        ask.Headers.Add(ChatHeaders.SessionToken, token);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(ask)).StatusCode);

        // A solution whose number isn't a number is a bad request, not a server error.
        var garbled = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(Convert.FromBase64String(solution)).Replace("\"number\":", "\"number\":\"x\",\"was\":", StringComparison.Ordinal)));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/chat/session", new { solution = garbled })).StatusCode);

        // One puzzle, one session: the same solution can't mint a second token.
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/chat/session", new { solution })).StatusCode);

        using var forged = new HttpRequestMessage(HttpMethod.Post, "/chat") { Content = JsonContent.Create(new { message = "Hi" }) };
        forged.Headers.Add(ChatHeaders.SessionToken, token![..^2] + "xx");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(forged)).StatusCode);
    }

    [Fact]
    public async Task With_the_human_check_off_there_is_no_challenge_endpoint()
    {
        var response = await _server.CreateClient().GetAsync("/chat/challenge");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_blank_human_check_secret_counts_as_unset()
    {
        var settings = new Dictionary<string, string> { ["Chat:HumanCheck:Provider"] = "altcha", ["Chat:HumanCheck:Secret"] = new string(' ', 40) };
        using var server = new ExampleServer(settings: settings);

        Assert.Equal(HttpStatusCode.OK, (await server.CreateClient().GetAsync("/chat/challenge")).StatusCode);
    }

    [Theory]
    [InlineData("Chat:HumanCheck:Provider", "captcha-service")]
    [InlineData("Chat:HumanCheck:Secret", "too-short")]
    [InlineData("Chat:HumanCheck:MaxNumber", "10")]
    public void Refuses_to_start_with_a_bad_human_check_setting(string key, string value)
    {
        var settings = new Dictionary<string, string> { ["Chat:HumanCheck:Provider"] = "altcha", [key] = value };
        using var server = new ExampleServer(settings: settings);

        Assert.ThrowsAny<Exception>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_without_a_model_id()
    {
        using var server = new ExampleServer(replaceModel: false);

        Assert.Throws<InvalidOperationException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_with_an_unknown_effort_level()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new() { ["Chat:Model:Model"] = "claude-opus-5-5", ["Chat:Model:Effort"] = "loww", ["Chat:Model:ApiKey"] = "unused" });

        Assert.Throws<ArgumentException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_with_a_limit_out_of_range()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:MaxToolRounds"] = "0" });

        Assert.Throws<ArgumentOutOfRangeException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_with_an_unknown_model_provider()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new()
        {
            ["Chat:Model:Provider"] = "bogus",
            ["Chat:Model:Model"] = "claude-opus-5-5",
        });

        Assert.Throws<ArgumentException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_with_an_unknown_effort_level_for_anthropic_meai()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new()
        {
            ["Chat:Model:Provider"] = "anthropic-meai",
            ["Chat:Model:Model"] = "claude-opus-5-5",
            ["Chat:Model:Effort"] = "loww",
            ["Chat:Model:ApiKey"] = "unused",
        });

        Assert.Throws<ArgumentException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_without_a_model_id_for_anthropic_meai()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new()
        {
            ["Chat:Model:Provider"] = "anthropic-meai",
        });

        Assert.Throws<InvalidOperationException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_without_a_model_id_for_gemini()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new()
        {
            ["Chat:Model:Provider"] = "gemini",
        });

        Assert.Throws<InvalidOperationException>(() => server.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_when_effort_is_set_for_gemini()
    {
        using var server = new ExampleServer(replaceModel: false, settings: new()
        {
            ["Chat:Model:Provider"] = "gemini",
            ["Chat:Model:Model"] = "gemini-3.8-flash",
            ["Chat:Model:Effort"] = "low",
            ["Chat:Model:ApiKey"] = "unused",
        });

        Assert.Throws<ArgumentException>(() => server.CreateClient());
    }

    private static Dictionary<string, string> WorkloadIdentitySettings(string provider) => new()
    {
        ["Chat:Model:Provider"] = provider,
        ["Chat:Model:Model"] = "claude-opus-5-5",
        ["Chat:Model:Auth"] = "workload-identity",
        ["Chat:Model:WorkloadIdentity:FederationRuleId"] = "fdrl_01contoso",
        ["Chat:Model:WorkloadIdentity:OrganizationId"] = "00000000-0000-4000-8000-000000000001",
        ["Chat:Model:WorkloadIdentity:TokenSource"] = "file",
        ["Chat:Model:WorkloadIdentity:Path"] = "/var/run/secrets/contoso/token",
        // Blank out any key on the machine running the tests (User Secrets or environment), which would (rightly) stop the server.
        ["Chat:Model:ApiKey"] = "",
        ["ANTHROPIC_API_KEY"] = "",
        ["ANTHROPIC_AUTH_TOKEN"] = "",
    };

    [Theory]
    [InlineData("anthropic")]
    [InlineData("anthropic-meai")]
    public async Task Starts_with_workload_identity_sign_in(string provider)
    {
        using var server = new ExampleServer(replaceModel: false, settings: WorkloadIdentitySettings(provider));

        var response = await server.CreateClient().GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("anthropic", "Chat:Model:ApiKey")]
    [InlineData("anthropic-meai", "Chat:Model:ApiKey")]
    [InlineData("anthropic", "ANTHROPIC_API_KEY")]
    public void Refuses_to_start_with_workload_identity_and_a_key(string provider, string keySetting)
    {
        var settings = WorkloadIdentitySettings(provider);
        settings[keySetting] = "unused";
        using var server = new ExampleServer(replaceModel: false, settings: settings);

        var error = Assert.Throws<InvalidOperationException>(() => server.CreateClient());
        Assert.Contains(keySetting, error.Message);
    }

    [Fact]
    public void Refuses_to_start_with_workload_identity_for_gemini()
    {
        var settings = WorkloadIdentitySettings("gemini");
        settings["Chat:Model:Model"] = "gemini-3.8-flash";
        using var server = new ExampleServer(replaceModel: false, settings: settings);

        var error = Assert.Throws<ArgumentException>(() => server.CreateClient());
        Assert.Contains("Chat:Model:Auth", error.Message);
    }

    [Fact]
    public async Task Round_trips_gemini_parallel_tool_calls_thought_signature_and_thinking_usage()
    {
        const string thoughtSignatureBase64 = "c2lnbmF0dXJlLWJ5dGVz";
        var round1Json = $$"""
            {
              "candidates": [
                {
                  "content": {
                    "role": "model",
                    "parts": [
                      {
                        "functionCall": { "name": "check_question", "args": { "question": "Has Jordan used Azure SQL?", "visitorLanguage": "en" } },
                        "thoughtSignature": "{{thoughtSignatureBase64}}"
                      },
                      {
                        "functionCall": { "name": "find_evidence", "args": { "skill": "Azure SQL" } }
                      }
                    ]
                  },
                  "finishReason": "STOP"
                }
              ],
              "usageMetadata": {
                "promptTokenCount": 100,
                "candidatesTokenCount": 20,
                "thoughtsTokenCount": 300,
                "totalTokenCount": 420
              }
            }
            """;
        const string round2Json = """
            {
              "candidates": [
                {
                  "content": {
                    "role": "model",
                    "parts": [ { "text": "Yes, Jordan led the order platform migration to Azure SQL." } ]
                  },
                  "finishReason": "STOP"
                }
              ],
              "usageMetadata": {
                "promptTokenCount": 200,
                "candidatesTokenCount": 15,
                "thoughtsTokenCount": 50,
                "totalTokenCount": 265
              }
            }
            """;

        var handler = new StubHttpHandler(round1Json, round2Json);
        var geminiClient = new Client(
            apiKey: "test-key",
            clientOptions: new Google.GenAI.Types.ClientOptions { HttpClientFactory = () => new HttpClient(handler, disposeHandler: false) });
        using var innerChatClient = geminiClient.AsIChatClient("gemini-3.8-flash");

        using var server = new ExampleServer(
            replaceModel: false,
            settings: new()
            {
                ["Chat:Model:Provider"] = "gemini",
                ["Chat:Model:Model"] = "gemini-3.8-flash",
                ["Chat:Model:ApiKey"] = "unused",
            },
            configureServices: services =>
            {
                services.AddKeyedSingleton<Func<IServiceProvider, IChatClient>>(
                    Program.InnerChatClientKey,
                    (_, _) => _ => innerChatClient);
            });

        var activities = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OnRecordTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var response = await server.CreateClient().PostAsJsonAsync("/chat", new { message = "Has Jordan used Azure SQL?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Answered", body.GetProperty("outcome").GetString());
        Assert.Equal("Yes, Jordan led the order platform migration to Azure SQL.", body.GetProperty("answer").GetString());

        // Round 2 outbound request must carry the thoughtSignature and separate functionResponse names for both tools.
        Assert.Equal(2, handler.RequestBodies.Count);
        Assert.Contains(thoughtSignatureBase64, handler.RequestBodies[1], StringComparison.Ordinal);

        using var round2Request = JsonDocument.Parse(handler.RequestBodies[1]);
        var contents = round2Request.RootElement.GetProperty("contents");
        var toolResponseParts = contents[contents.GetArrayLength() - 1].GetProperty("parts");
        var responseNames = toolResponseParts.EnumerateArray()
            .Where(p => p.TryGetProperty("functionResponse", out _))
            .Select(p => p.GetProperty("functionResponse").GetProperty("name").GetString())
            .ToList();
        Assert.Equal(["check_question", "find_evidence"], responseNames);

        // Settled token totals must include Gemini's thinking tokens: (100+320) + (200+65) = 685.
        var ask = Assert.Single(activities, a => a.OperationName == "chat.ask");
        Assert.Equal(300L, ask.GetTagItem("onrecord.chat.tokens.input"));
        Assert.Equal(385L, ask.GetTagItem("onrecord.chat.tokens.output"));
    }

    [Theory]
    [InlineData("anthropic-meai", "low")]
    [InlineData("gemini", "")]
    public async Task Answers_through_meai_provider_and_emits_zero_pii_gen_ai_telemetry(string provider, string effort)
    {
        const string sentinelQuestion = "SECRET-MEAI-QUESTION-412 about Azure SQL";
        const string sentinelAnswer = "SECRET-MEAI-ANSWER-513 from the order platform migration.";

        var stubClient = new StubMeaiChatClient();
        stubClient.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new FunctionCallContent("c0", "check_question", new Dictionary<string, object?> { ["question"] = sentinelQuestion, ["visitorLanguage"] = "en" }),
            new FunctionCallContent("c1", "find_evidence", new Dictionary<string, object?> { ["skill"] = "Azure SQL" }),
        ]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 80, OutputTokenCount = 15 },
        });
        stubClient.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new MeaiTextContent(sentinelAnswer),
        ]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 140, OutputTokenCount = 20 },
        });

        using var server = new ExampleServer(
            replaceModel: false,
            settings: new()
            {
                ["Chat:Model:Provider"] = provider,
                ["Chat:Model:Model"] = "test-meai-model",
                ["Chat:Model:Effort"] = effort,
                ["Chat:Model:ApiKey"] = "unused",
            },
            configureServices: services =>
            {
                // Swap only the innermost IChatClient factory so Program.cs's real UseOpenTelemetry
                // middleware (including EnableSensitiveData = false) is exercised end-to-end.
                services.AddKeyedSingleton<Func<IServiceProvider, IChatClient>>(
                    Program.InnerChatClientKey,
                    (_, _) => _ => stubClient);
            });

        var activities = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source =>
                source.Name == OnRecordTelemetry.Name
                || source.Name == Extensions.AiClientExperimentalSourceName
                || source.Name == Extensions.AiClientSourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var response = await server.CreateClient().PostAsJsonAsync("/chat", new { message = sentinelQuestion });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Answered", body.GetProperty("outcome").GetString());
        Assert.Equal(sentinelAnswer, body.GetProperty("answer").GetString());

        var genAiSpans = activities
            .Where(a => a.Source.Name is Extensions.AiClientExperimentalSourceName or Extensions.AiClientSourceName)
            .ToList();
        Assert.Equal(2, genAiSpans.Count);
        Assert.All(genAiSpans, span =>
        {
            Assert.Equal("chat", span.GetTagItem("gen_ai.operation.name"));
            Assert.Equal("test-meai-model", span.GetTagItem("gen_ai.request.model"));
            Assert.Equal("chat.model_call", span.Parent?.OperationName);
        });

        var inputTokens = genAiSpans.Select(s => Convert.ToInt64(s.GetTagItem("gen_ai.usage.input_tokens"))).Order().ToList();
        var outputTokens = genAiSpans.Select(s => Convert.ToInt64(s.GetTagItem("gen_ai.usage.output_tokens"))).Order().ToList();
        Assert.Equal([80L, 140L], inputTokens);
        Assert.Equal([15L, 20L], outputTokens);

        foreach (var forbidden in new[] { sentinelQuestion, sentinelAnswer, "Azure SQL" })
        {
            foreach (var activity in activities)
            {
                Assert.DoesNotContain(forbidden, activity.DisplayName, StringComparison.OrdinalIgnoreCase);
                foreach (var tag in activity.TagObjects)
                {
                    Assert.DoesNotContain(forbidden, tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
                }

                foreach (var evt in activity.Events)
                {
                    Assert.DoesNotContain(forbidden, evt.Name, StringComparison.OrdinalIgnoreCase);
                    foreach (var tag in evt.Tags)
                    {
                        Assert.DoesNotContain(forbidden, tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
        }
    }

    [Fact]
    public async Task Serves_a_swagger_page_in_development()
    {
        using var server = new ExampleServer(environment: "Development");
        using var client = server.CreateClient();

        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/", out _));
        var chat = paths.GetProperty("/chat").GetProperty("post");
        Assert.Equal(["200", "400", "401", "429", "503"], chat.GetProperty("responses").EnumerateObject().Select(response => response.Name).Order());
        Assert.Equal(
            "What has this person built with Azure?",
            chat.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("example").GetProperty("message").GetString());

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger")).StatusCode);
        Assert.Contains("\"/openapi/v1.json\"", await client.GetStringAsync("/swagger/index.js"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger")]
    [InlineData("/swagger/index.html")]
    public async Task Hides_the_swagger_page_in_production(string path)
    {
        using var server = new ExampleServer();
        using var client = server.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Exposes_health_and_alive_probes_without_listing_them_in_openapi(string environment)
    {
        using var server = new ExampleServer(environment: environment);
        using var client = server.CreateClient();

        var health = await client.GetAsync("/health");
        var alive = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("Healthy", await alive.Content.ReadAsStringAsync());

        if (environment == "Development")
        {
            using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
            var paths = document.RootElement.GetProperty("paths");
            Assert.False(paths.TryGetProperty("/health", out _));
            Assert.False(paths.TryGetProperty("/alive", out _));
        }
    }

    [Fact]
    public async Task Keeps_an_approved_source_tag_with_a_new_conversation_and_drops_others()
    {
        using var server = new ExampleServer(settings: new()
        {
            ["Chat:SourceTags:0"] = "newsletter",
            ["Chat:Limits:QuestionsPerClientPerHour"] = "10",
        });
        server.Model.Enqueue(Say("Jordan is a Senior Developer at Contoso."));
        server.Model.Enqueue(Say("Jordan is a Senior Developer at Contoso."));
        var http = server.CreateClient();

        var tagged = await (await http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?", source = "newsletter" })).Content.ReadFromJsonAsync<JsonElement>();
        var unknown = await (await http.PostAsJsonAsync("/chat", new { message = "Where does Jordan work?", source = "podcast" })).Content.ReadFromJsonAsync<JsonElement>();

        var log = server.Services.GetRequiredService<IConversationLog>();
        ConversationId.TryParse(tagged.GetProperty("conversationId").GetString(), out var taggedId);
        ConversationId.TryParse(unknown.GetProperty("conversationId").GetString(), out var unknownId);
        Assert.Equal("newsletter", (await log.GetAsync(taggedId!.Value))!.Source?.Value);
        Assert.Null((await log.GetAsync(unknownId!.Value))!.Source);
    }

    [Fact]
    public void Refuses_to_start_with_a_source_tag_that_is_not_a_short_label()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:SourceTags:0"] = "news letter" });

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient());
        Assert.Contains("Chat:SourceTags", error.ToString());
    }

    [Fact]
    public void The_local_search_is_off_without_a_model_folder()
    {
        using var server = new ExampleServer();
        using var client = server.CreateClient();

        Assert.Null(server.Services.GetService<RecordSearch>());
        Assert.False(server.Services.GetRequiredService<RecordToolbox>().HasSearch);
    }

    [Fact]
    public void The_local_search_wires_search_record_into_the_toolbox_when_configured()
    {
        using var server = new ExampleServer(
            settings: new() { ["Chat:Search:ModelPath"] = "fake-search-model" },
            configureServices: services => services.AddSingleton<ITextEmbedder>(new StubEmbedder()));
        using var client = server.CreateClient();

        Assert.NotNull(server.Services.GetService<RecordSearch>());
        var toolbox = server.Services.GetRequiredService<RecordToolbox>();
        Assert.True(toolbox.HasSearch);
        Assert.Contains(toolbox.Tools, t => t.Name == RecordToolText.SearchRecord);
    }

    [Fact]
    public void A_missing_search_model_stops_the_server_at_startup()
    {
        using var server = new ExampleServer(settings: new() { ["Chat:Search:ModelPath"] = "no-such-folder" });

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient());
        Assert.Contains("get-search-model.sh", error.ToString());
    }

    private static ChatModelReply Say(string text) =>
        new([new TextContent(text)], ChatStopReason.Finished, new ChatUsage(10, 5));

    private sealed class StubEmbedder : ITextEmbedder
    {
        public int MaxTokens => 100;
        public int CountTokens(string text) => text.Split(' ').Length;
        public float[] Embed(string text) => [1, 0];
    }

    private sealed class StubMeaiChatClient : IChatClient
    {
        private readonly Queue<ChatResponse> _replies = new();

        public void Enqueue(ChatResponse response) => _replies.Enqueue(response);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<MeaiChatMessage> messages,
            MeaiChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_replies.Dequeue());

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<MeaiChatMessage> messages,
            MeaiChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata)
                ? new ChatClientMetadata("stub-provider", defaultModelId: "test-meai-model")
                : null;

        public void Dispose()
        {
        }
    }

    private sealed class StubHttpHandler(params string[] replies) : HttpMessageHandler
    {
        private readonly Queue<string> _replies = new(replies);

        public List<string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestBodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_replies.Dequeue(), Encoding.UTF8, "application/json"),
            };
        }
    }
}
