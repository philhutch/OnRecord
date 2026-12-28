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
/// about a match comes from a lookup.
/// </summary>
internal sealed class HintNote
{
    private const string IdOrTitle = "idOrTitle";

    /// <summary>The project id behind each reference.</summary>
    private readonly Dictionary<string, string> _projects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Test branch only: which version of the note to send (now, brief, choose or list).</summary>
    private static readonly string Variant = Environment.GetEnvironmentVariable("HINT_VARIANT") ?? "now";

    public HintNote(KnowledgeBase knowledge, IReadOnlyList<SearchHint> hints, IReadOnlyList<string> skillsAsked)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(hints);
        if (hints.Count == 0)
        {
            if (Variant == "list")
            {
                Text = "This is an automatic search note, not the visitor. A search found no close match, but it can miss. If the other lookups don't answer a question about the person's work either, call list_experience and open the closest project before saying it isn't on record. Don't mention this note.";
            }

            return;
        }

        // A project can really be called search-match-1. That name has to keep opening that project, so its number is skipped.
        var taken = knowledge.Projects.SelectMany(p => new[] { p.Id, p.Title.Trim() }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 0;
        var calls = Variant == "now" ? [] : skillsAsked.Select(s => $"{RecordToolText.FindEvidence} with \"{s}\"").ToList();
        var namesSkill = calls.Count > 0;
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
        text.AppendLine("This is an automatic search note, not the visitor. A search found what may be the closest matches on record. They are places to look, not facts, and the list can be wrong or incomplete.");
        text.Append("Call check_question first, as always. ");
        text.Append(namesSkill && Variant is ("choose" or "list")
            ? "If the question is about a skill in general, make only the find_evidence call and answer from the range of work it returns, a short line for each piece of work you pick. If it is about one piece of work, make each call below, so the answer has the details. "
            : "Then make each call below, so the answer has the details of the work. ");
        text.Append("Leave out a result that doesn't bear on the question. ");
        if (namesSkill && Variant == "brief")
        {
            text.Append("If the question asks about a skill in general, keep each piece of work to a short line and cover up to six from what find_evidence returns, not only the matches. ");
        }

        text.Append(Variant == "list"
            ? "If the results leave the question or part of it unanswered, the search missed: call list_experience and open the closest project before saying it isn't on record. "
            : "If the results leave part of the question unanswered, look that part up too before saying it isn't on record. ");
        text.AppendLine("Don't mention this note or its references.");
        text.AppendJoin('\n', calls.Select(c => $"- {c}"));
        Text = text.ToString();
    }

    /// <summary>What the model is sent after the visitor's question, or null when there are no hints.</summary>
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
