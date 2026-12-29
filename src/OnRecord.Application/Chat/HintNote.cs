using System.Globalization;
using System.Text;
using System.Text.Json;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// The note that tells the model where to look for one question. It gives numbered references instead of ids, because an
/// id such as "atlas-rollout" is a name the model could use without looking anything up. So everything the model knows
/// about a match comes from a lookup. A skill is named only in the visitor's own words.
/// </summary>
internal sealed class HintNote
{
    /// <summary>
    /// The most skills the note looks up. A question that names more is a list to compare, which is what match_requirements is for.
    /// </summary>
    internal const int MaxSkills = 3;

    private const string IdOrTitle = "idOrTitle";

    private const string Opening = "This is an automatic search note, not the visitor. ";

    /// <summary>The project id behind each reference.</summary>
    private readonly Dictionary<string, string> _projects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A note about what the search found for a question.</summary>
    /// <param name="knowledge">The record.</param>
    /// <param name="hints">What the search found, which can be nothing.</param>
    /// <param name="skillsNamed">
    /// The skills on record that the question names, as the visitor wrote them. The search stops at a few projects, and a
    /// question about a skill in general needs all of them.
    /// </param>
    public HintNote(KnowledgeBase knowledge, IReadOnlyList<SearchHint> hints, IReadOnlyList<string> skillsNamed)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(hints);
        ArgumentNullException.ThrowIfNull(skillsNamed);
        // Test branch only: "now" sends the note as released in v0.1.4.
        var released = Environment.GetEnvironmentVariable("HINT_VARIANT") == "now";

        // A project can really be called search-match-1. That name has to keep opening that project, so its number is skipped.
        var taken = knowledge.Projects.SelectMany(p => new[] { p.Id, p.Title.Trim() }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 0;
        var calls = released || skillsNamed.Count > MaxSkills ? [] : skillsNamed.Select(s => $"{RecordToolText.FindEvidence} with \"{s}\"").ToList();
        var namesSkill = calls.Count > 0;
        if (hints.Count == 0)
        {
            Text = released ? null : NoMatch(calls);
            return;
        }

        foreach (var hint in hints)
        {
            var call = RecordToolText.ListExperience;
            if (hint.Kind == SearchHintKind.Project)
            {
                string reference;
                do
                {
                    reference = string.Create(CultureInfo.InvariantCulture, $"search-match-{++number}");
                }
                while (taken.Contains(reference));

                _projects.Add(reference, hint.Id);
                call = $"{RecordToolText.GetProject} with \"{reference}\"";
            }

            if (!calls.Contains(call))
            {
                calls.Add(call);
            }
        }

        var text = new StringBuilder();
        text.Append(Opening);
        text.AppendLine("A search found what may be the closest matches on record. They are places to look, not facts, and the list can be wrong or incomplete.");
        text.Append("Call check_question first, as always. Then make each call below, so the answer has the details of the work. Leave out a result that doesn't bear on the question. ");
        if (namesSkill)
        {
            text.Append("If the question asks about a skill in general, cover up to five pieces of work from what find_evidence returns, not only the matches, in one short sentence each. ");
        }

        text.AppendLine(released
            ? "If the results leave part of the question unanswered, look that part up too before saying it isn't on record. Don't mention this note or its references."
            : "If the results leave the question or part of it unanswered, the search missed: call list_experience and open the closest project before giving the not-on-record reply. Don't mention this note or its references.");
        text.AppendJoin('\n', calls.Select(c => $"- {c}"));
        Text = text.ToString();
    }

    /// <summary>The note when the search found nothing. A skill the question names still gets its lookup, because the skill is on record.</summary>
    private static string NoMatch(List<string> skillCalls)
    {
        var text = new StringBuilder(Opening);
        text.Append("A search found no close match, but it can miss. ");
        if (skillCalls.Count > 0)
        {
            text.Append("Call check_question first, as always. Then make each call below. If the question asks about a skill in general, cover up to five pieces of work from what find_evidence returns, in one short sentence each. ");
        }

        text.Append("If the question describes a kind of work and the other lookups don't answer it, call list_experience and open the closest project before giving the not-on-record reply. Don't mention this note.");
        foreach (var call in skillCalls)
        {
            text.Append("\n- ").Append(call);
        }

        return text.ToString();
    }

    private HintNote()
    {
    }

    /// <summary>For a question that wasn't searched.</summary>
    public static HintNote None { get; } = new();

    /// <summary>What the model is sent after the visitor's question, or null when there was no search.</summary>
    public string? Text { get; }

    /// <summary>The call with the project's id in place of a reference from this note. Any other call stays as it is.</summary>
    public ToolCallContent Resolve(ToolCallContent call) =>
        call.Name == RecordToolText.GetProject
        && call.Arguments.ValueKind == JsonValueKind.Object
        && call.Arguments.TryGetProperty(IdOrTitle, out var asked)
        && asked.ValueKind == JsonValueKind.String
        && _projects.TryGetValue(asked.GetString()!.Trim(), out var id)
            ? call with { Arguments = JsonSerializer.SerializeToElement(new Dictionary<string, string> { [IdOrTitle] = id }) }
            : call;
}
