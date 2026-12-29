using System.Diagnostics.CodeAnalysis;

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
    /// What the chat model gets of a job posting's turn, in place of its text: one line made from the record. Null for a question,
    /// and for a posting that names no skill on record.
    /// </summary>
    public string? HistoryNote { get; init; }
}

public sealed record Conversation(ConversationId Id, DateTimeOffset StartedAt, IReadOnlyList<ConversationTurn> Turns)
{
    /// <summary>The approved tag for where the chat started (see <see cref="SourceTag"/>), or null when it had none.</summary>
    public SourceTag? Source { get; init; }
}
