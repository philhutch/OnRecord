using OnRecord.Application.Search;
using OnRecord.Application.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// The names the model learned from this question's search hints, until a lookup returns them. A hint isn't evidence, so
/// an answer that names a skill, employer or project only a hint mentioned isn't backed yet, whatever other lookups found.
/// </summary>
internal sealed class HintedNames
{
    private readonly List<(SearchHint Hint, IReadOnlyList<string> Names)> _pending;

    public HintedNames(KnowledgeBase knowledge, IEnumerable<SearchHint> hints)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(hints);
        _pending = hints.Select(h => (h, NamesOf(knowledge, h))).ToList();
    }

    /// <summary>Counts what a lookup returned. A name in any of these texts no longer rests on a hint.</summary>
    public void Returned(IEnumerable<string> texts)
    {
        // A story's lines can break inside a name.
        var lines = texts.Select(AnswerVisitorQuestion.Normalize).ToList();
        _pending.RemoveAll(p => p.Names.Any(name => lines.Any(line => Mentions(line, name))));
    }

    /// <summary>The hints the answer names although no lookup returned them.</summary>
    public IReadOnlyList<SearchHint> OnlyHinted(string answer) =>
        _pending.Where(p => p.Names.Any(name => Mentions(answer, name))).Select(p => p.Hint).ToList();

    private static IReadOnlyList<string> NamesOf(KnowledgeBase knowledge, SearchHint hint) => hint.Kind switch
    {
        // An answer may use only one side of "OAuth 2.0 / OpenID Connect". Aliases are left out: the model isn't told
        // them, and some are ordinary words.
        SearchHintKind.Skill => [hint.Id, .. hint.Id.Split('/', StringSplitOptions.TrimEntries).Where(part => !IsShort(part))],
        SearchHintKind.Role => [hint.Id, .. knowledge.Roles.Where(r => r.Id == hint.Id).Select(r => r.Employer)],
        SearchHintKind.Project => knowledge.Projects.Where(p => p.Id == hint.Id).Select(p => p.Title).ToList(),
        _ => throw new ArgumentOutOfRangeException(nameof(hint)),
    };

    /// <summary>A short name such as "Go" has to match in its own capitals, because "go" is usually just a word.</summary>
    private static bool Mentions(string text, string name) =>
        TermMatcher.IndexesOfTerm(text, name).Any(i => !IsShort(name) || string.CompareOrdinal(text, i, name.Trim(), 0, name.Trim().Length) == 0);

    private static bool IsShort(string name) => RecordWording.Words(name).Count == 0;
}
