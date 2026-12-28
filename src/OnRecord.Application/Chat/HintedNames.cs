using OnRecord.Application.Search;
using OnRecord.Application.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// What this question's search hints told the model, until a lookup returns it too. A hint isn't evidence, so an answer
/// that uses a name only a hint gave isn't backed yet, whatever other lookups found. All a hint gives is an id, so the
/// names are the id itself and its words: "atlas-rollout" can become "the Atlas rollout" or "Atlas".
/// </summary>
/// <remarks>
/// A word of a project's id that its own page uses as well is left to <see cref="RecordWording"/>, which already compares
/// an answer with every project's words. On its own it is often an ordinary word, such as "order".
/// </remarks>
internal sealed class HintedNames
{
    private readonly List<(SearchHint Hint, string Phrase)> _phrases = [];
    private readonly List<(SearchHint Hint, string Word)> _words = [];

    public HintedNames(KnowledgeBase knowledge, IEnumerable<SearchHint> hints)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(hints);
        foreach (var hint in hints)
        {
            // The person's name can be in any answer.
            var words = RecordWording.Words(hint.Id);
            words.ExceptWith(RecordWording.Words(knowledge.Profile.Name));
            if (hint.Kind == SearchHintKind.Project)
            {
                words.ExceptWith(knowledge.Projects.Where(p => p.Id == hint.Id).SelectMany(RecordWording.WordsOf));
            }

            _phrases.Add((hint, Spaced(hint.Id)));
            _words.AddRange(words.Select(word => (hint, word)));
        }
    }

    /// <summary>Counts what a lookup returned. Each name needs to be returned itself: one of them doesn't stand for another.</summary>
    public void Returned(IEnumerable<string> texts)
    {
        foreach (var text in texts)
        {
            var (spaced, words) = (Spaced(text), RecordWording.Words(text));
            _phrases.RemoveAll(p => TermMatcher.ContainsTerm(spaced, p.Phrase));
            _words.RemoveAll(w => words.Contains(w.Word));
        }
    }

    /// <summary>The hints whose names the text uses although no lookup returned them.</summary>
    public IReadOnlyList<SearchHint> OnlyHinted(string text)
    {
        var (spaced, words) = (Spaced(text), RecordWording.Words(text));
        return _phrases.Where(p => TermMatcher.ContainsTerm(spaced, p.Phrase)).Select(p => p.Hint)
            .Concat(_words.Where(w => words.Contains(w.Word)).Select(w => w.Hint))
            .Distinct()
            .ToList();
    }

    /// <summary>The text with single spaces, also in place of the dashes and underscores that join the words of an id.</summary>
    private static string Spaced(string text) => AnswerVisitorQuestion.Normalize(text.Replace('-', ' ').Replace('_', ' '));
}
