using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace OnRecord.McpServer.Tests;

/// <summary>Calls the server through a real MCP client over Streamable HTTP, against the example person.</summary>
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
            ["find_evidence", "get_profile", "get_project", "list_experience", "match_requirements"],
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
        var missing = await CallAsync("get_project", new() { ["idOrTitle"] = "blockchain" });

        Assert.Equal("2023-02", project.GetProperty("start").GetString());
        Assert.StartsWith("## What", project.GetProperty("story").GetString());
        Assert.Equal("NotOnRecord", missing.GetProperty("status").GetString());
        Assert.Contains("jordan@example.com", missing.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Find_evidence_resolves_aliases_and_reports_status_as_a_word()
    {
        var evidence = await CallAsync("find_evidence", new() { ["skill"] = "ef core" });
        var listed = await CallAsync("find_evidence", new() { ["skill"] = "Kubernetes" });

        Assert.Equal("Evidenced", evidence.GetProperty("status").GetString());
        Assert.Equal("Entity Framework Core", evidence.GetProperty("skill").GetProperty("name").GetString());
        Assert.False(evidence.GetProperty("skill").TryGetProperty("names", out _));
        Assert.Equal("ListedWithoutEvidence", listed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Match_requirements_pairs_each_requirement_with_evidence()
    {
        var matches = await CallAsync("match_requirements", new() { ["requirements"] = new[] { "5+ years of C#", "Rust" } });

        Assert.Equal("Evidenced", matches[0].GetProperty("status").GetString());
        Assert.Equal("C#", matches[0].GetProperty("matchedSkills")[0].GetProperty("matchedTerm").GetString());
        Assert.Equal("NotOnRecord", matches[1].GetProperty("status").GetString());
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
        }
    }
}
