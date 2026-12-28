using System.Text;
using System.Text.Json;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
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

    private readonly RecordQueries _queries;
    private readonly ITextEmbedder _embedder;
    private readonly Action<Exception>? _onFailure;
    private readonly IReadOnlyList<RecordPassage> _passages;
    private readonly float[][] _vectors;
    private readonly WordIndex _words;

    /// <summary>Reads the whole record, so make one per knowledge folder and keep it.</summary>
    /// <param name="onFailure">Called when a search fails. The question is then answered without hints.</param>
    public RecordSearch(RecordQueries queries, KnowledgeBase knowledge, ITextEmbedder embedder, Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _embedder = embedder ?? throw new ArgumentNullException(nameof(embedder));
        _onFailure = onFailure;
        _passages = RecordPassages.Split(knowledge, embedder.CountTokens, embedder.MaxTokens);
        _vectors = _passages.Select(p => embedder.Embed(p.Text)).ToArray();
        _words = new WordIndex(_passages.Select(p => p.Text).ToArray(), knowledge.Profile.Name);
    }

    /// <summary>How many passages the record was split into.</summary>
    public int PassageCount => _passages.Count;

    /// <summary>The closest matches, best first. Empty when nothing is close enough, or when the search failed.</summary>
    public IReadOnlyList<SearchHint> Find(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        try
        {
            return Rank(question);
        }
#pragma warning disable CA1031 // A hint is optional: whatever goes wrong here, the visitor still gets an answer.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _onFailure?.Invoke(ex);
            return [];
        }
    }

    private SearchHint[] Rank(string question)
    {
        var asked = _embedder.Embed(question);
        var words = _words.Score(question);

        // The lookups already find a skill the question names, so it doesn't need a hint.
        var named = _queries.MatchRequirements([question]).Requirements.Single().Skills.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);

        var best = _passages
            .Select((passage, i) => (passage.Source, Score: ((1 - WordShare) * Math.Max(0, Dot(asked, _vectors[i]))) + (WordShare * Math.Tanh(words[i] / 5))))
            .Where(x => x.Source.Kind != SearchHintKind.Skill || !named.Contains(x.Source.Id))
            .GroupBy(x => x.Source, x => x.Score)
            .Select(g => (Source: g.Key, Score: g.Max()))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Source.Id, StringComparer.Ordinal)
            .Take(MaxHints)
            .ToArray();

        var floor = best.Length == 0 ? 0 : Math.Max(MinScore, best[0].Score * MinShareOfBest);
        return best.Where(x => x.Score >= floor).Select(x => x.Source).ToArray();
    }

    /// <summary>The note that goes to the model after the visitor's question, or null when there are no hints.</summary>
    internal static string? Note(IReadOnlyList<SearchHint> hints)
    {
        if (hints.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        text.AppendLine("This is an automatic search note, not the visitor. These may be the closest matches on record. They are places to look, not facts, and the list can be wrong or incomplete.");
        text.AppendLine("Call check_question first, as always. Then call get_project for each project id below that could bear on the question, so the answer has the details of the work. If they leave part of the question unanswered, look that part up too before saying it isn't on record. Don't mention this note.");
        text.Append(JsonSerializer.Serialize(hints.Select(h => new { kind = h.Kind.ToString().ToLowerInvariant(), id = h.Id })));
        return text.ToString();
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
