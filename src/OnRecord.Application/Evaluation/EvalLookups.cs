using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>Shared helpers for both tiers: where a message is routed, and the approved reply an entry gives.</summary>
internal static class EvalLookups
{
    /// <summary>
    /// Routes a message the way <c>AnswerVisitorQuestion</c> does before calling a model: a trigger word first, then
    /// small talk, then the first check_question candidate, else the record.
    /// </summary>
    public static (QuestionRoute Route, string? Entry) Route(RecordQueries queries, string message)
    {
        var text = message.Trim();
        if (queries.MatchTrigger(text) is { } triggered)
        {
            return (QuestionRoute.Trigger, triggered.Entry.Question);
        }

        if (queries.MatchSmallTalk(text) is { } smallTalk)
        {
            return (QuestionRoute.SmallTalk, smallTalk.Name);
        }

        var first = queries.CheckQuestion(text).Candidates.FirstOrDefault();
        return first switch
        {
            { Kind: QuestionCandidateKind.ApprovedAnswer } => (QuestionRoute.Approved, first.FaqQuestion),
            { Kind: QuestionCandidateKind.DeclinedTopic } => (QuestionRoute.Declined, first.DeclinedTopic),
            _ => (QuestionRoute.Record, null),
        };
    }

    /// <summary>The approved reply of the named entry, or null when there is no such entry (or the route has none).</summary>
    public static string? EntryReply(KnowledgeBase knowledge, QuestionRoute route, string entry)
    {
        var name = entry.Trim();
        bool Same(string other) => string.Equals(other.Trim(), name, StringComparison.OrdinalIgnoreCase);
        return route switch
        {
            QuestionRoute.SmallTalk => knowledge.Policy.SmallTalk.FirstOrDefault(s => Same(s.Name))?.Reply,
            QuestionRoute.Trigger => knowledge.Faq.FirstOrDefault(f => Same(f.Question) && f.Triggers.Count > 0)?.Answer,
            QuestionRoute.Approved => knowledge.Faq.FirstOrDefault(f => Same(f.Question))?.Answer,
            QuestionRoute.Declined => knowledge.Policy.DeclinedTopics.FirstOrDefault(t => Same(t.Topic))?.Response,
            _ => null,
        };
    }

    public static bool SameEntry(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Text with runs of whitespace made single spaces, for comparing replies word for word.</summary>
    public static string Normalize(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string Describe(QuestionRoute route, string? entry) => entry is null
        ? Name(route)
        : $"{Name(route)} '{entry}'";

    public static string Name(QuestionRoute route) => route switch
    {
        QuestionRoute.SmallTalk => "smallTalk",
        _ => route.ToString().ToLowerInvariant(),
    };
}
