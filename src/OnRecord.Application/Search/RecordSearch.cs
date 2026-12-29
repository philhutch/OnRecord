using OnRecord.Application.Ports;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Search;

/// <summary>
/// Finds what on record may bear on a question, also when the question uses other words than the record does. It
/// combines closeness in meaning (<see cref="ITextEmbedder"/>) with shared words (<see cref="WordIndex"/>).
/// The result is a list of hints for the chat model, never evidence: see docs/search.md.
/// </summary>
public sealed class RecordSearch
{
    /// <summary>The most hints one question gets.</summary>
    public const int MaxHints = 3;

    // Fitted for all-MiniLM-L6-v2 on made-up questions (issue #134). Another model needs other values.
    private const double WordShare = 0.2;
    private const double MinScore = 0.29;
    private const double MinShareOfBest = 0.65;

    private readonly ITextEmbedder _embedder;
    private readonly Action<Exception>? _onFailure;
    private readonly IReadOnlyList<RecordPassage> _passages;
    private readonly float[][] _vectors;
    private readonly WordIndex _words;

    /// <summary>Reads the whole record, so make one per knowledge folder and keep it.</summary>
    /// <param name="onFailure">Called when a search fails. The question is then answered without hints.</param>
    public RecordSearch(KnowledgeBase knowledge, ITextEmbedder embedder, Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _onFailure = onFailure;
        _passages = RecordPassages.Split(knowledge, embedder.CountTokens, embedder.MaxTokens);
        _vectors = _passages.Select(p => embedder.Embed(p.Text)).ToArray();
        _words = new WordIndex(_passages.Select(p => p.Text).ToArray(), knowledge.Profile.Name);
    }

    /// <summary>How many passages the record was split into.</summary>
    public int PassageCount => _passages.Count;

    /// <summary>The closest matches, best first. Empty when nothing is close enough, or when the search failed.</summary>
    public IReadOnlyList<SearchHint> Find(string question) => TryFind(question, out var hints) ? hints : [];

    /// <summary>Like <see cref="Find"/>, but false when the search failed, which says nothing about what is on record.</summary>
    /// <param name="hints">The closest matches, best first. Empty when nothing is close enough.</param>
    public bool TryFind(string question, out IReadOnlyList<SearchHint> hints)
    {
        ArgumentNullException.ThrowIfNull(question);
        return Try(() => Rank(question), [], out hints);
    }

    /// <summary>
    /// How close each project is to a text, by project id: the score of its closest passage. This only puts projects in order. It doesn't
    /// say that one fits, because the closest of all can still be far off.
    /// </summary>
    /// <returns>False when the search failed.</returns>
    public bool TryScoreProjects(string text, out IReadOnlyDictionary<string, double> closeness)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Try(
            () => Score(text).Where(x => x.Source.Kind == SearchHintKind.Project).ToDictionary(x => x.Source.Id, x => x.Score, StringComparer.Ordinal),
            new Dictionary<string, double>(),
            out closeness);
    }

    private bool Try<T>(Func<T> search, T whenFailed, out T result)
    {
        try
        {
            result = search();
            return true;
        }
#pragma warning disable CA1031 // The search is optional: whatever goes wrong here, the visitor still gets an answer.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _onFailure?.Invoke(ex);
            result = whenFailed;
            return false;
        }
    }

    /// <summary>The score of each role and project: that of its closest passage.</summary>
    private IEnumerable<(SearchHint Source, double Score)> Score(string text)
    {
        var asked = _embedder.Embed(text);
        var words = _words.Score(text);
        return _passages
            .Select((passage, i) => (passage.Source, Score: ((1 - WordShare) * Math.Max(0, Dot(asked, _vectors[i]))) + (WordShare * Math.Tanh(words[i] / 5))))
            .GroupBy(x => x.Source, x => x.Score)
            .Select(g => (Source: g.Key, Score: g.Max()));
    }

    private SearchHint[] Rank(string question)
    {
        var best = Score(question)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Source.Id, StringComparer.Ordinal)
            .Take(MaxHints)
            .ToArray();

        var floor = best.Length == 0 ? 0 : Math.Max(MinScore, best[0].Score * MinShareOfBest);
        return best.Where(x => x.Score >= floor).Select(x => x.Source).ToArray();
    }

    private static double Dot(float[] left, float[] right)
    {
        var sum = 0f;
        for (var i = 0; i < left.Length; i++)
        {
            sum += left[i] * right[i];
        }

        return sum;
    }
}
