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

    /// <summary>The reference assigned to each project id in this turn, so repeated hints reuse the same reference.</summary>
    private readonly Dictionary<string, string> _referencesByProject = new(StringComparer.Ordinal);

    /// <summary>Project ids and titles already in the record, so generated references never shadow a real project.</summary>
    private readonly HashSet<string> _taken;

    private readonly bool _readOnly;
    private int _number;

    /// <summary>A note about what the search found for a question.</summary>
    /// <param name="knowledge">The record.</param>
    /// <param name="hints">What the search found, which can be nothing.</param>
    /// <param name="skillsNamed">
    /// The skills on record that the question names, as the visitor wrote them. The search stops at a few projects, and a
    /// question about a skill in general needs all of them.
    /// </param>
    /// <param name="hasSearchTool">True when the model also has the <c>search_record</c> tool available in this turn.</param>
    public HintNote(KnowledgeBase knowledge, IReadOnlyList<SearchHint> hints, IReadOnlyList<string> skillsNamed, bool hasSearchTool = false)
        : this(knowledge)
    {
        ArgumentNullException.ThrowIfNull(hints);
        ArgumentNullException.ThrowIfNull(skillsNamed);
        var calls = skillsNamed.Count > MaxSkills ? [] : skillsNamed.Select(s => $"{RecordToolText.FindEvidence} with \"{s}\"").ToList();
        var namesSkill = calls.Count > 0;
        if (hints.Count == 0)
        {
            Text = NoMatch(calls, hasSearchTool);
            return;
        }

        foreach (var hint in hints)
        {
            var call = hint.Kind == SearchHintKind.Project
                ? $"{RecordToolText.GetProject} with \"{RegisterProject(hint.Id)}\""
                : RecordToolText.ListExperience;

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

        text.AppendLine("If the results leave the question or part of it unanswered, the search missed: call list_experience and open the closest project before giving the not-on-record reply. Don't mention this note or its references.");
        text.AppendJoin('\n', calls.Select(c => $"- {c}"));
        Text = text.ToString();
    }

    /// <summary>The note when the search found nothing. A skill the question names still gets its lookup, because the skill is on record.</summary>
    private static string NoMatch(List<string> skillCalls, bool hasSearchTool)
    {
        var text = new StringBuilder(Opening);
        text.Append("A search found no close match, but it can miss. ");
        if (skillCalls.Count > 0)
        {
            text.Append("Call check_question first, as always. Then make each call below. If the question asks about a skill in general, cover up to five pieces of work from what find_evidence returns, in one short sentence each. ");
        }

        text.Append(hasSearchTool
            ? $"If the question describes a kind of work and the other lookups don't answer it, call {RecordToolText.SearchRecord} with a short query in the record's language when the visitor wrote in another language or asks a follow-up, or call list_experience and open the closest project before giving the not-on-record reply. Don't mention this note."
            : "If the question describes a kind of work and the other lookups don't answer it, call list_experience and open the closest project before giving the not-on-record reply. Don't mention this note.");
        foreach (var call in skillCalls)
        {
            text.Append("\n- ").Append(call);
        }

        return text.ToString();
    }

    private HintNote(KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        // A project can really be called search-match-1. That name has to keep opening that project, so its number is skipped.
        _taken = knowledge.Projects.SelectMany(p => new[] { p.Id, p.Title.Trim() }).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private HintNote()
    {
        _taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _readOnly = true;
    }

    /// <summary>For a question with no search tool and no search note. Immutable.</summary>
    public static HintNote None { get; } = new();

    /// <summary>A fresh per-turn reference map with no automatic note text, for turns where <c>search_record</c> may still be called.</summary>
    public static HintNote Empty(KnowledgeBase knowledge) => new(knowledge);

    /// <summary>What the model is sent after the visitor's question, or null when there was no search.</summary>
    public string? Text { get; }

    /// <summary>
    /// Returns the turn-scoped opaque reference (such as <c>search-match-1</c>) for <paramref name="projectId"/>,
    /// assigning a fresh one if this turn hasn't referenced that project yet.
    /// </summary>
    public string RegisterProject(string projectId)
    {
        if (_readOnly)
        {
            throw new InvalidOperationException("Cannot register search references on HintNote.None.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        if (_referencesByProject.TryGetValue(projectId, out var existing))
        {
            return existing;
        }

        string reference;
        do
        {
            reference = string.Create(CultureInfo.InvariantCulture, $"search-match-{++_number}");
        }
        while (_taken.Contains(reference));

        _projects.Add(reference, projectId);
        _referencesByProject.Add(projectId, reference);
        return reference;
    }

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
