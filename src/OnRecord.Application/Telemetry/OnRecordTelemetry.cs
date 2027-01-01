using System.Diagnostics;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Tools;

namespace OnRecord.Application.Telemetry;

/// <summary>
/// Built-in <see cref="System.Diagnostics"/> tracing helpers for OnRecord.
/// Records operational metadata only (outcomes, round counts, known tool names, token counts, duration) — never
/// visitor questions, job postings, answers, tool arguments, IP addresses or client keys.
/// </summary>
public static class OnRecordTelemetry
{
    public const string Name = "OnRecord";

    public static readonly ActivitySource ActivitySource = new(Name);

    private static readonly HashSet<string> KnownToolNames = new(StringComparer.Ordinal)
    {
        RecordToolText.GetProfile,
        RecordToolText.GetOverview,
        RecordToolText.ListExperience,
        RecordToolText.GetProject,
        RecordToolText.ListSkills,
        RecordToolText.ListEducation,
        RecordToolText.FindEvidence,
        RecordToolText.MatchRequirements,
        RecordToolText.CheckQuestion,
        RecordToolText.SearchRecord,
    };

    public static string SanitizeToolName(string? toolName) =>
        toolName is not null && KnownToolNames.Contains(toolName) ? toolName : "unknown";

    public static Activity? StartChatAsk() =>
        ActivitySource.StartActivity("chat.ask", ActivityKind.Internal);

    public static Activity? StartJobMatch() =>
        ActivitySource.StartActivity("job.match", ActivityKind.Internal);

    public static Activity? StartModelCall(int round, long reservedTokens)
    {
        var activity = ActivitySource.StartActivity("chat.model_call", ActivityKind.Client);
        if (activity is not null)
        {
            activity.SetTag("onrecord.chat.round", round);
            activity.SetTag("onrecord.chat.tokens.reserved", reservedTokens);
        }

        return activity;
    }

    public static Activity? StartToolCall(string host, string toolName)
    {
        var safeName = SanitizeToolName(toolName);
        var activity = ActivitySource.StartActivity($"{host}.tool_call", ActivityKind.Internal);
        if (activity is not null)
        {
            activity.SetTag("onrecord.tool.host", host);
            activity.SetTag("onrecord.tool.name", safeName);
        }

        return activity;
    }

    public static void RecordChatOutcome(
        Activity? activity,
        OnRecordMetrics? metrics,
        ChatOutcome outcome,
        TimeSpan duration,
        int rounds,
        int toolCalls,
        long reservedTokens,
        long inputTokens,
        long outputTokens,
        string? fallbackReason = null,
        int searchHints = 0,
        string? secondLook = null)
    {
        if (activity is not null)
        {
            activity.SetTag("onrecord.chat.outcome", outcome.ToString());
            activity.SetTag("onrecord.chat.rounds", rounds);
            activity.SetTag("onrecord.chat.tool_calls", toolCalls);
            activity.SetTag("onrecord.chat.search_hints", searchHints);
            activity.SetTag("onrecord.chat.tokens.reserved", reservedTokens);
            activity.SetTag("onrecord.chat.tokens.input", inputTokens);
            activity.SetTag("onrecord.chat.tokens.output", outputTokens);
            if (!string.IsNullOrEmpty(fallbackReason))
            {
                activity.SetTag("onrecord.chat.fallback", fallbackReason);
            }

            if (secondLook is not null)
            {
                activity.SetTag("onrecord.chat.second_look", secondLook);
            }
        }

        metrics?.RecordChatOutcome(outcome, duration, rounds);
    }

    /// <summary>Records how many lines a posting gave and how many of them name a skill on record, never which.</summary>
    public static void RecordJobMatch(Activity? activity, OnRecordMetrics? metrics, JobMatchResult result, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (activity is not null)
        {
            activity.SetTag("onrecord.match.outcome", result.Outcome.ToString());
            activity.SetTag("onrecord.match.requirements", result.Requirements.Count);
            activity.SetTag("onrecord.match.requirements_found", result.Requirements.Count(r => r.Places.Count > 0));
            activity.SetTag("onrecord.match.lines_skipped", result.Skipped.Count);
        }

        metrics?.RecordJobMatch(result.Outcome, duration);
    }

    /// <summary>
    /// Records how many lines the chat model got to and pointed to something for, never which or what. A line that it didn't get to is one
    /// whose call failed, was late or didn't fit in the budget.
    /// </summary>
    internal static void RecordRelatedWork(Activity? activity, IReadOnlyList<MatchedRequirement> requirements, IReadOnlyList<ModelUse> calls)
    {
        if (activity is not null)
        {
            activity.SetTag("onrecord.match.related.calls", calls.Count);
            activity.SetTag("onrecord.match.related.calls_made", calls.Sum(c => c.Calls));
            activity.SetTag("onrecord.match.related.lines_read", requirements.Count(r => r.Related is not null));
            activity.SetTag("onrecord.match.related.lines_found", requirements.Count(r => r.Related is { Count: > 0 }));
            activity.SetTag("onrecord.match.related.tokens.input", calls.Sum(c => c.InputTokens));
            activity.SetTag("onrecord.match.related.tokens.output", calls.Sum(c => c.OutputTokens));
        }
    }

    public static void RecordModelUsage(Activity? activity, OnRecordMetrics? metrics, ChatUsage usage, ChatStopReason stopReason)
    {
        if (activity is not null)
        {
            activity.SetTag("onrecord.chat.tokens.input", usage.InputTokens);
            activity.SetTag("onrecord.chat.tokens.output", usage.OutputTokens);
            // Part of the input count above, kept apart so a trace shows whether the prompt cache is working.
            activity.SetTag("onrecord.chat.tokens.cache_read", usage.CacheReadTokens);
            activity.SetTag("onrecord.chat.tokens.cache_write", usage.CacheWriteTokens);
            activity.SetTag("onrecord.chat.stop_reason", stopReason.ToString());
        }

        metrics?.RecordModelUsage(usage);
    }

    public static void RecordToolInvocation(
        Activity? activity, OnRecordMetrics? metrics, string host, string toolName, TimeSpan duration, bool isError)
    {
        if (activity is not null)
        {
            activity.SetTag("onrecord.tool.is_error", isError);
            if (isError)
            {
                activity.SetStatus(ActivityStatusCode.Error);
            }
        }

        metrics?.RecordToolInvocation(host, toolName, duration, isError);
    }

    /// <summary>Executes a host tool invocation inside a zero-PII span and records its duration and count.</summary>
    public static T TraceTool<T>(string host, string toolName, Func<T> execute, OnRecordMetrics? metrics = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(execute);

        var started = Stopwatch.GetTimestamp();
        using var activity = StartToolCall(host, toolName);
        try
        {
            var result = execute();
            RecordToolInvocation(activity, metrics, host, toolName, Stopwatch.GetElapsedTime(started), isError: false);
            return result;
        }
        catch (Exception ex)
        {
            activity?.SetTag("error.type", ex.GetType().FullName);
            RecordToolInvocation(activity, metrics, host, toolName, Stopwatch.GetElapsedTime(started), isError: true);
            throw;
        }
    }
}
