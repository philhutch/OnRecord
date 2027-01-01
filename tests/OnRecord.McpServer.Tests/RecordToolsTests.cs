using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.McpServer.Tests;

/// <summary>Calls the server through a real MCP client over Streamable HTTP, against the example person.</summary>
[Collection("MCP telemetry")]
public sealed class RecordToolsTests : IClassFixture<RecordToolsTests.ExampleServer>, IAsyncLifetime
{
    private readonly ExampleServer _server;
    private McpClient _client = null!;

    public RecordToolsTests(ExampleServer server) => _server = server;

    public async Task InitializeAsync() => _client = await _server.ConnectAsync();

    public async Task DisposeAsync() => await _client.DisposeAsync();

    [Fact]
    public async Task Lists_one_read_only_tool_per_lookup()
    {
        var tools = await _client.ListToolsAsync();

        Assert.Equal(
            ["check_question", "find_evidence", "get_overview", "get_profile", "get_project", "list_education", "list_experience", "list_skills", "match_requirements"],
            tools.Select(t => t.Name).Order());
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint));
    }

    [Fact]
    public void Sends_instructions_built_from_the_profile_and_policy()
    {
        var instructions = _client.ServerInstructions;

        Assert.NotNull(instructions);
        Assert.Contains("Jordan Sample", instructions);
        Assert.Contains("third person", instructions);
        Assert.Contains("jordan@example.com", instructions);
        Assert.Contains("- Compensation:", instructions);
        Assert.Contains("check_question", instructions);
        Assert.Contains("list_skills", instructions);
        Assert.Contains("a shared keyword isn't enough", instructions);
        Assert.Contains("look through list_skills for the closest one", instructions);
        Assert.Contains("Never give a project's end month as the month Jordan Sample left", instructions);
        Assert.Contains("A role can also end in a promotion", instructions);
    }

    [Fact]
    public async Task List_skills_and_list_education_read_the_example()
    {
        var categories = await CallAsync("list_skills");
        var education = await CallAsync("list_education");

        var languages = categories.EnumerateArray().Single(c => c.GetProperty("category").GetString() == "Languages");
        var csharp = languages.GetProperty("skills")[0];
        Assert.Equal("C#", csharp.GetProperty("name").GetString());
        Assert.Contains("csharp", csharp.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(3, csharp.GetProperty("projectCount").GetInt32());
        Assert.Equal("Example State University", education[0].GetProperty("institution").GetString());
    }

    [Fact]
    public async Task Get_overview_features_the_chosen_highlights()
    {
        var overview = await CallAsync("get_overview");

        Assert.Equal("Senior Backend Developer (.NET, Azure)", overview.GetProperty("headline").GetString());
        Assert.Equal(
            ["order-platform-migration", "tenant-authorization"],
            overview.GetProperty("highlights").EnumerateArray().Select(h => h.GetProperty("id").GetString()));
        Assert.Equal("Contoso Ltd.", overview.GetProperty("roles")[0].GetProperty("employer").GetString());
        Assert.Equal("C#", overview.GetProperty("coreSkills")[0].GetString());
    }

    [Fact]
    public async Task Get_profile_returns_the_profile()
    {
        var profile = await CallAsync("get_profile");

        Assert.Equal("Jordan Sample", profile.GetProperty("name").GetString());
        Assert.Equal("2026-11-27", profile.GetProperty("lastUpdated").GetString());
    }

    [Fact]
    public async Task List_experience_puts_the_current_role_first()
    {
        var roles = await CallAsync("list_experience");

        Assert.Equal("contoso", roles[0].GetProperty("roleId").GetString());
        Assert.EndsWith("to present", roles[0].GetProperty("period").GetString());
    }

    [Fact]
    public async Task Get_project_returns_the_story_or_says_it_is_not_on_record()
    {
        var project = await CallAsync("get_project", new() { ["idOrTitle"] = "order-platform-migration" });
        var missing = await CallAsync("get_project", new() { ["idOrTitle"] = "  blockchain  " });
        var byWords = await CallAsync("get_project", new() { ["idOrTitle"] = "migration live" });
        var symbol = await CallAsync("get_project", new() { ["idOrTitle"] = "F#" });

        Assert.Equal("2023-02", project.GetProperty("start").GetString());
        Assert.StartsWith("## What", project.GetProperty("story").GetString());
        Assert.Equal("Contoso Ltd.", project.GetProperty("role").GetProperty("employer").GetString());
        Assert.EndsWith("to present", project.GetProperty("role").GetProperty("period").GetString());
        Assert.Equal("blockchain", missing.GetProperty("query").GetString());
        Assert.Equal("NotOnRecord", missing.GetProperty("status").GetString());
        Assert.Contains("jordan@example.com", missing.GetProperty("message").GetString());
        Assert.Equal("order-platform-migration", byWords.GetProperty("id").GetString());
        Assert.Equal("NotOnRecord", symbol.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Find_evidence_resolves_aliases_and_reports_status_as_a_word()
    {
        var evidence = await CallAsync("find_evidence", new() { ["skill"] = "ef core" });
        var listed = await CallAsync("find_evidence", new() { ["skill"] = "Kubernetes" });

        Assert.Equal("Evidenced", evidence.GetProperty("status").GetString());
        Assert.Equal("Entity Framework Core", evidence.GetProperty("skill").GetProperty("name").GetString());
        Assert.False(evidence.GetProperty("skill").TryGetProperty("names", out _));
        Assert.False(evidence.GetProperty("skill").TryGetProperty("aliases", out _));
        Assert.False(evidence.GetProperty("skill").TryGetProperty("evidenceProjectIds", out _));
        Assert.Equal("ListedWithoutEvidence", listed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Match_requirements_cites_projects_by_id_and_lists_each_once()
    {
        var result = await CallAsync("match_requirements", new() { ["requirements"] = new[] { "5+ years of C#", "dotnet on Kubernetes", "Rust" } });
        var requirements = result.GetProperty("requirements");
        var projects = result.GetProperty("projects");

        Assert.Equal("Evidenced", requirements[0].GetProperty("status").GetString());
        Assert.False(requirements[0].GetProperty("skills")[0].TryGetProperty("matchedTerm", out _));
        Assert.Equal("dotnet", requirements[1].GetProperty("skills")[0].GetProperty("matchedTerm").GetString());
        Assert.Equal(
            ["Evidenced", "ListedWithoutEvidence"],
            requirements[1].GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("status").GetString()));
        Assert.Equal(3, requirements[0].GetProperty("projectIds").GetArrayLength());
        Assert.Equal("NotOnRecord", requirements[2].GetProperty("status").GetString());
        Assert.Equal(3, projects.GetArrayLength());
        Assert.All(projects.EnumerateArray(), p => Assert.True(p.TryGetProperty("title", out _)));
    }

    [Fact]
    public async Task Match_requirements_caps_the_projects_per_requirement_on_request()
    {
        var result = await CallAsync("match_requirements", new() { ["requirements"] = new[] { "C#" }, ["maxProjects"] = 1 });
        var match = result.GetProperty("requirements")[0];

        Assert.Equal(1, match.GetProperty("projectIds").GetArrayLength());
        Assert.Equal(2, match.GetProperty("moreProjects").GetInt32());
        Assert.Equal(1, result.GetProperty("projects").GetArrayLength());
    }

    [Fact]
    public async Task Match_requirements_enforces_the_default_requirement_cap()
    {
        var tools = await _client.ListToolsAsync();
        var matchSchema = tools.Single(t => t.Name == "match_requirements").ProtocolTool.InputSchema;
        Assert.Equal(RecordToolbox.MaxRequirements, matchSchema.GetProperty("properties").GetProperty("requirements").GetProperty("maxItems").GetInt32());
        Assert.Equal(1, matchSchema.GetProperty("properties").GetProperty("maxProjects").GetProperty("minimum").GetInt32());

        var atLimit = await CallAsync("match_requirements", new()
        {
            ["requirements"] = Enumerable.Repeat("C#", RecordToolbox.MaxRequirements).ToArray(),
        });
        Assert.Equal(RecordToolbox.MaxRequirements, atLimit.GetProperty("requirements").GetArrayLength());

        var overLimit = await _client.CallToolAsync("match_requirements", new Dictionary<string, object?>
        {
            ["requirements"] = Enumerable.Repeat("C#", RecordToolbox.MaxRequirements + 1).ToArray(),
        });
        Assert.True(overLimit.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(overLimit.Content)).Text;
        Assert.Contains($"at most {RecordToolbox.MaxRequirements}", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Check_question_returns_candidates_or_none()
    {
        var faq = await CallAsync("check_question", new() { ["question"] = "Is Jordan willing to relocate?" });
        var declined = await CallAsync("check_question", new() { ["question"] = "What salary does Jordan expect?" });
        var record = await CallAsync("check_question", new() { ["question"] = "How did the order migration keep the error rate low?" });
        var move = await CallAsync("check_question", new() { ["question"] = "How did Jordan move the order domain to Azure SQL?" });

        var approved = faq.GetProperty("candidates")[0];
        Assert.Equal("ApprovedAnswer", approved.GetProperty("kind").GetString());
        Assert.StartsWith("Jordan prefers hybrid work", approved.GetProperty("reply").GetString());
        Assert.False(approved.TryGetProperty("declinedTopic", out _));
        var decline = declined.GetProperty("candidates")[0];
        Assert.Equal("DeclinedTopic", decline.GetProperty("kind").GetString());
        Assert.Equal("Compensation", decline.GetProperty("declinedTopic").GetString());
        Assert.Contains("jordan@example.com", decline.GetProperty("reply").GetString());
        Assert.Equal(0, record.GetProperty("candidates").GetArrayLength());
        Assert.Equal(0, move.GetProperty("candidates").GetArrayLength());
    }

    [Fact]
    public async Task Check_question_marks_a_trigger_match_and_only_that()
    {
        var triggered = await CallAsync("check_question", new() { ["question"] = "Would Jordan relocate for the Ramblers?" });
        var ordinary = await CallAsync("check_question", new() { ["question"] = "Would Jordan relocate?" });

        var club = Assert.Single(triggered.GetProperty("candidates").EnumerateArray());
        Assert.True(club.GetProperty("triggered").GetBoolean());
        Assert.Contains("example.com/ramblers", club.GetProperty("reply").GetString());
        var relocate = Assert.Single(ordinary.GetProperty("candidates").EnumerateArray());
        Assert.False(relocate.TryGetProperty("triggered", out var flag) && flag.GetBoolean());
        Assert.StartsWith("Jordan prefers hybrid work", relocate.GetProperty("reply").GetString());
    }

    [Fact]
    public async Task Answers_are_compact_json()
    {
        var result = await _client.CallToolAsync("list_experience");
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

        Assert.DoesNotContain("\n  ", text);
        Assert.False(JsonDocument.Parse(text).RootElement[0].GetProperty("projects")[0].TryGetProperty("employer", out _));
    }

    [Fact]
    public async Task Exposes_health_and_alive_probes()
    {
        using var client = _server.CreateClient();

        var health = await client.GetAsync("/health");
        var alive = await client.GetAsync("/alive");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("Healthy", await alive.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Records_mcp_tool_call_span_and_metric_without_arguments_or_results()
    {
        const string sentinelSkill = "SECRET-SKILL-QUERY-554";
        var activities = new ConcurrentBag<Activity>();
        var metricTools = new ConcurrentBag<string>();

        using (var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OnRecordTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        })
        using (var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == OnRecordTelemetry.Name && instrument.Name == "onrecord.tool.calls")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        })
        {
            meterListener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == "onrecord.tool.name" && tag.Value is string name)
                    {
                        metricTools.Add(name);
                    }
                }
            });
            ActivitySource.AddActivityListener(activityListener);
            meterListener.Start();

            await CallAsync("find_evidence", new() { ["skill"] = sentinelSkill });
        }

        var span = Assert.Single(activities, a =>
            a.OperationName == "mcp.tool_call"
            && Equals(a.GetTagItem("onrecord.tool.name"), "find_evidence"));
        Assert.Equal("mcp", span.GetTagItem("onrecord.tool.host"));
        Assert.Equal(false, span.GetTagItem("onrecord.tool.is_error"));
        foreach (var tag in span.TagObjects)
        {
            Assert.DoesNotContain(sentinelSkill, tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("find_evidence", Assert.Single(metricTools));
    }

    [Fact]
    public void Refuses_to_start_without_a_knowledge_folder()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Knowledge:Path", "");
        });

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Knowledge:Path", error.Message);
    }

    [Fact]
    public void Refuses_to_start_when_the_knowledge_folder_is_missing()
    {
        var missing = Path.Combine(Path.GetTempPath(), "onrecord-missing-" + Guid.NewGuid().ToString("N"));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Knowledge:Path", missing);
        });

        Assert.Throws<KnowledgeLoadException>(() => factory.CreateClient());
    }

    [Fact]
    public void Refuses_to_start_when_the_knowledge_folder_is_invalid()
    {
        var invalid = Path.Combine(Path.GetTempPath(), "onrecord-invalid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(invalid);
        try
        {
            File.WriteAllText(Path.Combine(invalid, "profile.yaml"), "name: [unterminated");
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseSetting("Knowledge:Path", invalid);
            });

            Assert.Throws<KnowledgeLoadException>(() => factory.CreateClient());
        }
        finally
        {
            Directory.Delete(invalid, recursive: true);
        }
    }

    private async Task<JsonElement> CallAsync(string tool, Dictionary<string, object?>? arguments = null)
    {
        var result = await _client.CallToolAsync(tool, arguments);

        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public sealed class ExampleServer : WebApplicationFactory<Program>
    {
        private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
        private readonly Dictionary<string, string>? _settings;
        private readonly Action<IServiceCollection>? _configureServices;

        public ExampleServer() : this(null, null)
        {
        }

        internal ExampleServer(
            Dictionary<string, string>? settings = null,
            Action<IServiceCollection>? configureServices = null)
        {
            _settings = settings;
            _configureServices = configureServices;
        }

        public async Task<McpClient> ConnectAsync()
        {
            var http = CreateClient();
            var transport = new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                },
                http,
                ownsHttpClient: true);
            return await McpClient.CreateAsync(transport);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Knowledge:Path", Example);
            foreach (var (key, value) in _settings ?? [])
            {
                builder.UseSetting(key, value);
            }

            if (_configureServices is not null)
            {
                builder.ConfigureTestServices(_configureServices);
            }
        }
    }
}
