using System.Diagnostics.CodeAnalysis;
using OnRecord.Application.JobMatch;

namespace OnRecord.Application.Chat;

/// <summary>A random id for one chat. It carries nothing about the visitor.</summary>
public readonly record struct ConversationId
{
    private ConversationId(string value) => Value = value;

    public string Value { get; }

    public static ConversationId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>Accepts only the 32-character hex form that <see cref="New"/> makes.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out ConversationId? id)
    {
        id = null;
        if (text is null || text.Length != 32 || !Guid.TryParseExact(text, "N", out _))
        {
            return false;
        }

        id = new ConversationId(text.ToLowerInvariant());
        return true;
    }

    public override string ToString() => Value;
}

/// <summary>
/// One question and the answer given, with the tools the model called on the way. Or a job posting and what is on record for
/// it, with <c>match_job_posting</c> as its only tool.
/// </summary>
public sealed record ConversationTurn(DateTimeOffset At, string Question, string Answer, IReadOnlyList<string> ToolsCalled)
{
    /// <summary>
    /// What the chat model gets in history in place of <see cref="Answer"/>: for a job posting, one line naming the
    /// matched skills from the record; for a translated answer, the redacted record-language draft so follow-up turns
    /// stay grounded in the record's language. Null otherwise.
    /// </summary>
    public string? HistoryNote { get; init; }

    /// <summary>
    /// What kind of answer this was. Null for a job posting, and for a turn logged before the log kept it.
    /// </summary>
    public ChatReplyKind? ReplyKind { get; init; }

    /// <summary>True when the turn is a job posting and what is on record for it, not a question.</summary>
    public bool IsJobPosting => ToolsCalled.Contains(MatchTurn.ToolName);

    /// <summary>The answer in the record's language when <see cref="Answer"/> is a translation of it, or null.</summary>
    public string? RecordDraft => IsJobPosting ? null : HistoryNote;
}

public sealed record Conversation(ConversationId Id, DateTimeOffset StartedAt, IReadOnlyList<ConversationTurn> Turns)
{
    /// <summary>The approved tag for where the chat started (see <see cref="SourceTag"/>), or null when it had none.</summary>
    public SourceTag? Source { get; init; }
}
