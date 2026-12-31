using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;

namespace OnRecord.McpServer;

/// <summary>
/// Optional local semantic search tool for the MCP server (enabled when <c>Mcp:Search:ModelPath</c> is configured).
/// Returns stateless <see cref="SearchHint"/> ids only — never titles, summaries, stories, or evidence.
/// </summary>
[McpServerToolType]
public sealed class SearchTools(
    RecordSearch search,
    OnRecordMetrics? metrics = null)
{
    private const string TelemetryHost = "mcp";

    [McpServerTool(Name = RecordToolText.SearchRecord, Title = "Search the record", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(RecordToolText.SearchRecordDescription)]
    public McpSearchResult SearchRecord(
        [Description(RecordToolText.SearchRecordQuery)] string query) =>
        OnRecordTelemetry.TraceTool(TelemetryHost, RecordToolText.SearchRecord, () =>
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                throw new McpException("'query' is required and must be a non-empty string.");
            }

            if (query.Length > RecordToolbox.MaxSearchQueryLength)
            {
                throw new McpException($"Keep search queries to at most {RecordToolbox.MaxSearchQueryLength} characters.");
            }

            if (!search.TryFind(query, out var hints))
            {
                return new McpSearchResult([], RecordToolText.SearchUnavailableNote);
            }

            return hints.Count == 0
                ? new McpSearchResult([], RecordToolText.SearchNoMatchNote)
                : new McpSearchResult(hints, RecordToolText.McpSearchHintsNote);
        }, metrics);

    /// <summary>Adds <see cref="RecordToolbox.MaxSearchQueryLength"/> to the advertised <c>search_record</c> schema.</summary>
    internal static void ApplySchemaLimits(McpServerOptions serverOptions)
    {
        if (serverOptions.ToolCollection is null
            || !serverOptions.ToolCollection.TryGetPrimitive(RecordToolText.SearchRecord, out var tool)
            || JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText()) is not JsonObject schema
            || schema["properties"] is not JsonObject properties
            || properties["query"] is not JsonObject query)
        {
            return;
        }

        query["maxLength"] = RecordToolbox.MaxSearchQueryLength;
        tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }
}

/// <summary>Result of <c>search_record</c> in stateless MCP: hints of where to look, never evidence.</summary>
public sealed record McpSearchResult(IReadOnlyList<SearchHint> Hints, string Note);
