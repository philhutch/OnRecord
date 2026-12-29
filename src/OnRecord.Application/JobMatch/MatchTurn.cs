using System.Text;
using OnRecord.Application.Chat;
using OnRecord.Application.Queries;

namespace OnRecord.Application.JobMatch;

/// <summary>
/// How a matched posting is kept in its conversation. The log holds the posting and the result, masked like any other turn. The
/// chat model never gets either, because a posting is someone else's text, and long. It gets
/// <see cref="ConversationTurn.HistoryNote"/> instead: one line made from the record.
/// </summary>
internal static class MatchTurn
{
    /// <summary>Marks the turn in <see cref="ConversationTurn.ToolsCalled"/>, which every store keeps.</summary>
    public const string ToolName = "match_job_posting";

    private const string QuestionInHistory = "[I pasted a job posting here. Its text is left out.]";
    private const int ProjectsPerSkill = 3;

    public static ConversationTurn Create(DateTimeOffset at, string posting, JobMatchResult result) =>
        new(at, Masked(posting), Masked(result.Answer ?? TextOf(result.Requirements)), [ToolName]) { HistoryNote = NoteOn(result.Requirements) };

    /// <summary>
    /// A turn as the chat model may see it. A question stays as it is. A posting becomes its note, or null when it has none: also from a
    /// store that doesn't keep notes, so that the posting's text can never go in its place.
    /// </summary>
    public static ConversationTurn? ForHistory(ConversationTurn turn) =>
        !turn.ToolsCalled.Contains(ToolName) ? turn
        : string.IsNullOrWhiteSpace(turn.HistoryNote) ? null
        : turn with { Question = QuestionInHistory, Answer = turn.HistoryNote };

    /// <summary>Only the names that the record uses, never the posting's own words for them.</summary>
    private static string? NoteOn(IReadOnlyList<MatchedRequirement> requirements)
    {
        var skills = requirements.SelectMany(r => r.Places).Select(p => p.Skill).Distinct(StringComparer.Ordinal).ToList();
        return skills.Count == 0 ? null : $"Skills on record that the posting names: {string.Join(", ", skills)}.";
    }

    /// <summary>The result as plain text, in the groups that the page shows.</summary>
    private static string TextOf(IReadOnlyList<MatchedRequirement> requirements)
    {
        var text = new StringBuilder();

        void Add(string title, Func<MatchedRequirement, bool> belongs)
        {
            foreach (var requirement in requirements.Where(belongs).OrderBy(r => r.NiceToHave))
            {
                if (title.Length > 0)
                {
                    text.Append(text.Length > 0 ? "\n" : "").Append(title).Append('\n');
                    title = "";
                }

                text.Append("- ").Append(requirement.Text).Append(requirement.NiceToHave ? " (nice to have)\n" : "\n");
                foreach (var skill in requirement.Places.DistinctBy(p => p.Skill))
                {
                    text.Append("  ").Append(skill.Skill).Append(": ").Append(EvidenceFor(skill, requirement.Projects)).Append('\n');
                }
            }
        }

        Add("Found on record", r => r.Places.Any(p => p.Status == EvidenceStatus.Evidenced));
        Add("Listed, with no project to show it", r => r.Places.Count > 0 && r.Places.All(p => p.Status != EvidenceStatus.Evidenced));
        Add("Worth asking about", r => r.Places.Count == 0);
        return text.ToString().TrimEnd('\n');
    }

    private static string EvidenceFor(SkillPlace skill, IReadOnlyList<ShowingProject> projects)
    {
        var showing = projects.Where(p => p.Skills.Contains(skill.Skill)).Select(p => p.Title).ToList();
        return showing.Count == 0
            ? "listed, with no project to show it"
            : string.Join("; ", showing.Take(ProjectsPerSkill)) + (showing.Count > ProjectsPerSkill ? $"; and {showing.Count - ProjectsPerSkill} more" : "");
    }

    /// <summary>Line by line, because a phone number can have spaces in it, and two lines that end and start with numbers aren't one.</summary>
    private static string Masked(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(TranscriptRedactor.Redact));
}
