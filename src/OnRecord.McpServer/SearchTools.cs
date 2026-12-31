using System.ComponentModel;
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

            if (!search.TryFind(query, out var hints))
            {
                return new McpSearchResult([], RecordToolText.SearchUnavailableNote);
            }

            return hints.Count == 0
                ? new McpSearchResult([], RecordToolText.SearchNoMatchNote)
                : new McpSearchResult(hints, RecordToolText.McpSearchHintsNote);
        }, metrics);
}

/// <summary>Result of <c>search_record</c> in stateless MCP: hints of where to look, never evidence.</summary>
public sealed record McpSearchResult(IReadOnlyList<SearchHint> Hints, string Note);
