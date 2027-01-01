using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Protocol;
using OnRecord.Application.Ports;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;

namespace OnRecord.McpServer.Tests;

/// <summary>Tests the optional <c>search_record</c> tool over Streamable HTTP when <c>Mcp:Search:ModelPath</c> is set.</summary>
[Collection("MCP telemetry")]
public sealed class SearchToolsTests
{
    [Fact]
    public async Task Exposes_search_record_with_stateless_id_hints_only_when_configured()
    {
        var embedder = new TopicEmbedder("tenant", "customers kept apart");
        await using var server = new RecordToolsTests.ExampleServer(
            settings: new Dictionary<string, string> { ["Mcp:Search:ModelPath"] = "fake-search-model" },
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<ITextEmbedder>(embedder)));
        await using var client = await server.ConnectAsync();

        var tools = await client.ListToolsAsync();
        Assert.Equal(
            ["check_question", "find_evidence", "get_overview", "get_profile", "get_project", "list_education", "list_experience", "list_skills", "match_requirements", "search_record"],
            tools.Select(t => t.Name).Order());
        var searchTool = tools.Single(t => t.Name == RecordToolText.SearchRecord);
        Assert.True(searchTool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.Equal(
            RecordToolbox.MaxSearchQueryLength,
            searchTool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("query").GetProperty("maxLength").GetInt32());
        Assert.Contains(RecordToolText.SearchRecord, client.ServerInstructions);

        var hit = await CallAsync(client, RecordToolText.SearchRecord, new() { ["query"] = "customers kept apart" });
        var hints = hit.GetProperty("hints").EnumerateArray().ToArray();
        var projectHint = Assert.Single(hints, h => h.GetProperty("kind").GetString() == "Project");
        Assert.Equal("tenant-authorization", projectHint.GetProperty("id").GetString());
        // Stateless hints return only { kind, id } — never title, summary, or story.
        Assert.Equal(["id", "kind"], projectHint.EnumerateObject().Select(p => p.Name).Order());
        Assert.Contains("get_project", hit.GetProperty("note").GetString());
        Assert.DoesNotContain("Multi-tenant sign-in", hit.GetRawText());

        var miss = await CallAsync(client, RecordToolText.SearchRecord, new() { ["query"] = "sourdough bread" });
        Assert.Empty(miss.GetProperty("hints").EnumerateArray());
        Assert.Contains("list_experience", miss.GetProperty("note").GetString());
    }

    [Fact]
    public async Task Rejects_blank_query_and_handles_embedder_failure_without_crashing()
    {
        var embedder = new TopicEmbedder("tenant");
        await using var server = new RecordToolsTests.ExampleServer(
            settings: new Dictionary<string, string> { ["Mcp:Search:ModelPath"] = "fake-search-model" },
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<ITextEmbedder>(embedder)));
        await using var client = await server.ConnectAsync();

        var blank = await client.CallToolAsync(RecordToolText.SearchRecord, new Dictionary<string, object?> { ["query"] = "   " });
        Assert.True(blank.IsError);

        var tooLong = await client.CallToolAsync(RecordToolText.SearchRecord, new Dictionary<string, object?> { ["query"] = new string('a', RecordToolbox.MaxSearchQueryLength + 1) });
        Assert.True(tooLong.IsError);

        var atLimit = await CallAsync(client, RecordToolText.SearchRecord, new() { ["query"] = new string('a', RecordToolbox.MaxSearchQueryLength) });
        Assert.True(atLimit.TryGetProperty("hints", out _));

        embedder.Failure = new InvalidDataException("Broken.");
        var failed = await CallAsync(client, RecordToolText.SearchRecord, new() { ["query"] = "tenant" });
        Assert.Empty(failed.GetProperty("hints").EnumerateArray());
        Assert.Contains("unavailable", failed.GetProperty("note").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Records_mcp_telemetry_for_search_record_without_query_or_results()
    {
        const string sentinelQuery = "SECRET-SEARCH-QUERY-991 tenant";
        var embedder = new TopicEmbedder("tenant");
        await using var server = new RecordToolsTests.ExampleServer(
            settings: new Dictionary<string, string> { ["Mcp:Search:ModelPath"] = "fake-search-model" },
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<ITextEmbedder>(embedder)));
        await using var client = await server.ConnectAsync();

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

            await CallAsync(client, RecordToolText.SearchRecord, new() { ["query"] = sentinelQuery });
        }

        var span = Assert.Single(activities, a =>
            a.OperationName == "mcp.tool_call"
            && Equals(a.GetTagItem("onrecord.tool.name"), RecordToolText.SearchRecord));
        Assert.Equal("mcp", span.GetTagItem("onrecord.tool.host"));
        Assert.Equal(false, span.GetTagItem("onrecord.tool.is_error"));
        foreach (var tag in span.TagObjects)
        {
            Assert.DoesNotContain("SECRET-SEARCH-QUERY-991", tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tenant-authorization", tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(RecordToolText.SearchRecord, metricTools);
    }

    [Fact]
    public void Refuses_to_start_when_search_model_folder_is_missing()
    {
        var example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
        var missing = Path.Combine(Path.GetTempPath(), "onrecord-missing-search-" + Guid.NewGuid().ToString("N"));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Knowledge:Path", example);
            b.UseSetting("Mcp:Search:ModelPath", missing);
        });

        Assert.Throws<FileNotFoundException>(() => factory.CreateClient());
    }

    private static async Task<JsonElement> CallAsync(ModelContextProtocol.Client.McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments);
        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed class TopicEmbedder(params string[] topic) : ITextEmbedder
    {
        public Exception? Failure { get; set; }
        public int MaxTokens => 100;
        public int CountTokens(string text) => text.Split(' ').Length;

        public float[] Embed(string text)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            return topic.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)) ? [1, 0] : [0, 0];
        }
    }
}
