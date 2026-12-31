using System.Text;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Queries;

namespace OnRecord.Application.JobMatch;

/// <summary>
/// How a matched posting is kept in its conversation. The log holds the posting and the result, masked like any other turn. The
/// chat model never gets either, because a posting is someone else's text, and long. It gets
/// <see cref="ConversationTurn.HistoryNote"/> instead: one line made from the record, without what AI picked, because a pick is no evidence.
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
    /// A turn as the chat model may see it. A translated chat turn keeps the visitor's question and uses its
    /// record-language draft (<see cref="ConversationTurn.HistoryNote"/>, including its language tag) as the answer so
    /// later turns keep drafting in the record's language. A posting becomes its note, or null when it has none: also
    /// from a store that doesn't keep notes, so that the posting's text can never go in its place.
    /// </summary>
    public static ConversationTurn? ForHistory(ConversationTurn turn) =>
        !turn.ToolsCalled.Contains(ToolName)
            ? string.IsNullOrWhiteSpace(turn.HistoryNote) ? turn : turn with { Answer = turn.HistoryNote }
        : string.IsNullOrWhiteSpace(turn.HistoryNote) ? null
        : turn with { Question = QuestionInHistory, Answer = turn.HistoryNote };

    /// <summary>Only the names that the record uses, never the posting's own words for them.</summary>
    private static string? NoteOn(IReadOnlyList<MatchedRequirement> requirements)
    {
        var skills = requirements.SelectMany(r => r.Places).Select(p => p.Skill).Distinct(StringComparer.Ordinal).ToList();
        return skills.Count == 0 ? null : $"Skills on record that the posting names: {string.Join(", ", skills)}.";
    }

    /// <summary>The result as plain text, in the groups that the page shows. What AI picked says so.</summary>
    private static string TextOf(IReadOnlyList<MatchedRequirement> requirements)
    {
        var text = new StringBuilder();

        // When AI got to none of the lines, the page says so once, above them all.
        var isPartlyRead = requirements.Any(r => r.Related is not null) && requirements.Any(r => r.Related is null);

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
                    text.Append("  ").Append(skill.Skill).Append(": ").Append(EvidenceFor(skill.Skill, requirement.Projects)).Append('\n');
                }

                foreach (var row in requirement.Related ?? [])
                {
                    AddRow(row);
                }

                if (isPartlyRead && requirement.Related is null)
                {
                    text.Append("  AI didn't get to this line\n");
                }
            }
        }

        void AddRow(RelatedRow row)
        {
            var label = row.Link == RelatedLink.Closest ? "Closest on record, picked by AI" : "Related, picked by AI";
            var projects = row.Sources.Select(s => new ShowingProject(s.Id, s.Title, s.Skills)).ToList();
            foreach (var what in row.Skills.Count == 0 ? [Titles(projects)] : row.Skills.Select(s => $"{s}: {EvidenceFor(s, projects)}"))
            {
                text.Append("  ").Append(label).Append(": ").Append(what).Append('\n');
            }

            if (row.Quote is not null)
            {
                text.Append("    \"").Append(row.Quote).Append('"').Append(projects.Count > 1 ? $" ({projects[0].Title})" : "").Append('\n');
            }
        }

        Add("Found on record", r => r.Places.Any(p => p.Status == EvidenceStatus.Evidenced));
        Add("Related on record", r => r.Places.Count == 0 && r.Related is { Count: > 0 });
        Add("Listed, with no project to show it", r => r.Places.Count > 0 && r.Places.All(p => p.Status != EvidenceStatus.Evidenced));
        Add("Worth asking about", r => r.Places.Count == 0 && r.Related is not { Count: > 0 });
        return text.ToString().TrimEnd('\n');
    }

    private static string EvidenceFor(string skill, IReadOnlyList<ShowingProject> projects)
    {
        var showing = projects.Where(p => p.Skills.Contains(skill)).ToList();
        return showing.Count == 0 ? "listed, with no project to show it" : Titles(showing);
    }

    private static string Titles(IReadOnlyList<ShowingProject> projects) =>
        string.Join("; ", projects.Take(ProjectsPerSkill).Select(p => p.Title)) + (projects.Count > ProjectsPerSkill ? $"; and {projects.Count - ProjectsPerSkill} more" : "");

    /// <summary>Line by line, because a phone number can have spaces in it, and two lines that end and start with numbers aren't one.</summary>
    private static string Masked(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(TranscriptRedactor.Redact));
}
