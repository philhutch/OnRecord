using System.Diagnostics;
using System.Diagnostics.Metrics;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;

namespace OnRecord.Application.Telemetry;

/// <summary>
/// DI-managed <see cref="Meter"/> instruments for OnRecord, created through the built-in <see cref="IMeterFactory"/>.
/// Records operational metadata only (outcomes, round counts, known tool names, token counts, duration) — never
/// visitor questions, job postings, answers, tool arguments, IP addresses or client keys.
/// </summary>
public sealed class OnRecordMetrics
{
    private readonly Counter<long> _chatQuestions;
    private readonly Histogram<double> _chatDuration;
    private readonly Histogram<int> _chatRounds;
    private readonly Counter<long> _chatTokensReserved;
    private readonly Counter<long> _chatTokensInput;
    private readonly Counter<long> _chatTokensOutput;
    private readonly Counter<long> _matchPostings;
    private readonly Histogram<double> _matchDuration;
    private readonly Counter<long> _toolCalls;
    private readonly Histogram<double> _toolDuration;

    public OnRecordMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(OnRecordTelemetry.Name);

        _chatQuestions = meter.CreateCounter<long>(
            "onrecord.chat.questions",
            unit: "{question}",
            description: "Number of visitor questions handled by the chat engine.");

        _chatDuration = meter.CreateHistogram<double>(
            "onrecord.chat.duration",
            unit: "ms",
            description: "End-to-end duration of handling a visitor question.");

        _chatRounds = meter.CreateHistogram<int>(
            "onrecord.chat.rounds",
            unit: "{round}",
            description: "Number of model rounds executed to answer a visitor question.");

        _chatTokensReserved = meter.CreateCounter<long>(
            "onrecord.chat.tokens.reserved",
            unit: "{token}",
            description: "Upper-bound tokens reserved against the daily budget before model calls.");

        _chatTokensInput = meter.CreateCounter<long>(
            "onrecord.chat.tokens.input",
            unit: "{token}",
            description: "Actual input tokens reported by the chat model.");

        _chatTokensOutput = meter.CreateCounter<long>(
            "onrecord.chat.tokens.output",
            unit: "{token}",
            description: "Actual output tokens reported by the chat model.");

        _matchPostings = meter.CreateCounter<long>(
            "onrecord.match.postings",
            unit: "{posting}",
            description: "Number of job postings handled.");

        _matchDuration = meter.CreateHistogram<double>(
            "onrecord.match.duration",
            unit: "ms",
            description: "End-to-end duration of matching a job posting.");

        _toolCalls = meter.CreateCounter<long>(
            "onrecord.tool.calls",
            unit: "{call}",
            description: "Number of RecordQueries tool invocations across hosts.");

        _toolDuration = meter.CreateHistogram<double>(
            "onrecord.tool.duration",
            unit: "ms",
            description: "Duration of individual RecordQueries tool invocations.");
    }

    public void RecordChatOutcome(ChatOutcome outcome, TimeSpan duration, int rounds)
    {
        var tags = new TagList { { "onrecord.chat.outcome", outcome.ToString() } };
        _chatQuestions.Add(1, tags);
        _chatDuration.Record(duration.TotalMilliseconds, tags);
        if (rounds > 0)
        {
            _chatRounds.Record(rounds);
        }
    }

    public void RecordJobMatch(JobMatchOutcome outcome, TimeSpan duration)
    {
        var tags = new TagList { { "onrecord.match.outcome", outcome.ToString() } };
        _matchPostings.Add(1, tags);
        _matchDuration.Record(duration.TotalMilliseconds, tags);
    }

    public void RecordTokenReservation(long reservedTokens)
    {
        if (reservedTokens > 0)
        {
            _chatTokensReserved.Add(reservedTokens);
        }
    }

    public void RecordModelUsage(ChatUsage usage)
    {
        if (usage.InputTokens > 0)
        {
            _chatTokensInput.Add(usage.InputTokens);
        }

        if (usage.OutputTokens > 0)
        {
            _chatTokensOutput.Add(usage.OutputTokens);
        }
    }

    public void RecordToolInvocation(string host, string toolName, TimeSpan duration, bool isError)
    {
        var safeName = OnRecordTelemetry.SanitizeToolName(toolName);
        var callTags = new TagList
        {
            { "onrecord.tool.host", host },
            { "onrecord.tool.name", safeName },
            { "onrecord.tool.is_error", isError },
        };
        _toolCalls.Add(1, callTags);

        var durationTags = new TagList
        {
            { "onrecord.tool.host", host },
            { "onrecord.tool.name", safeName },
        };
        _toolDuration.Record(duration.TotalMilliseconds, durationTags);
    }
}

