using System.Text.RegularExpressions;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.LocalSearch;

namespace JobMatchTrial;

/// <summary>One sentence of a role's or project's description. The number is the same in every version of the prompt.</summary>
internal sealed record Sentence(int Number, bool IsRole, string Id, string Text);

/// <summary>How close one passage is to a line: in meaning, in shared words, and both together as the chat weighs them.</summary>
internal readonly record struct Hit(int Passage, double Meaning, double Word, double Score);

/// <summary>A made-up record with its sentences numbered, and the chat's own local search over its passages.</summary>
internal sealed partial class TrialRecord
{
    private readonly MiniLmEmbedder _embedder;
    private readonly IReadOnlyList<RecordPassage> _passages;
    private readonly Sentence[][] _ofPassage;
    private readonly float[][] _vectors;
    private readonly WordIndex _words;

    private TrialRecord(KnowledgeBase knowledge, MiniLmEmbedder embedder)
    {
        Knowledge = knowledge;
        Queries = new RecordQueries(knowledge);
        _embedder = embedder;
        _passages = RecordPassages.Split(knowledge, embedder.CountTokens, embedder.MaxTokens);
        _vectors = _passages.Select(p => embedder.Embed(p.Text)).ToArray();
        _words = new WordIndex(_passages.Select(p => p.Text).ToArray(), knowledge.Profile.Name);

        // Number the sentences in the order of the passages: roles first, then each project's summary and story.
        var number = 0;
        _ofPassage = _passages.Select(passage =>
        {
            var isRole = passage.Source.Kind == SearchHintKind.Role;
            var id = passage.Source.Id;
            var role = isRole ? knowledge.Roles.Single(r => r.Id == id) : null;
            var prefix = role is null ? knowledge.Projects.Single(p => p.Id == id).Title + ". " : $"{role.Title}, {role.Employer}. ";
            if (!passage.Text.StartsWith(prefix, StringComparison.Ordinal) || !passage.Text.EndsWith('.'))
            {
                throw new InvalidOperationException($"A passage of {id} was cut, so its sentences can't be numbered: {passage.Text}");
            }

            return SentenceBreak().Split(Marks().Replace(passage.Text[prefix.Length..], "")).Select(text => new Sentence(++number, isRole, id, text)).ToArray();
        }).ToArray();
        Sentences = _ofPassage.SelectMany(s => s).ToArray();
    }

    public KnowledgeBase Knowledge { get; }

    public RecordQueries Queries { get; }

    public IReadOnlyList<Sentence> Sentences { get; }

    public int PassageCount => _passages.Count;

    public static async Task<TrialRecord> LoadAsync(string folder, MiniLmEmbedder embedder) =>
        new(await new FileKnowledgeStore(folder).LoadAsync(), embedder);

    /// <summary>The names of the skills that the line's own words match, as match_requirements finds them.</summary>
    public string[] Matched(string line) => Queries.MatchRequirements([line]).Requirements[0].Skills.Select(s => s.Name).ToArray();

    /// <summary>The sentences in up to ten passages: the five closest in meaning, and the five that share the most words.</summary>
    public Sentence[] Pick(string line)
    {
        var hits = Hits(line);
        return hits.OrderByDescending(h => h.Meaning).Take(5)
            .Concat(hits.Where(h => h.Word > 0).OrderByDescending(h => h.Word).Take(5))
            .Select(h => h.Passage).Distinct().Order()
            .SelectMany(i => _ofPassage[i]).ToArray();
    }

    /// <summary>The place of the first passage with a sentence that fits, when the passages are ordered as the chat's search does.</summary>
    public int? Rank(string line, Func<Sentence, bool> fits)
    {
        var place = Hits(line).OrderByDescending(h => h.Score).Select((h, i) => (Place: i + 1, Fits: _ofPassage[h.Passage].Any(fits))).FirstOrDefault(x => x.Fits).Place;
        return place == 0 ? null : place;
    }

    /// <summary>The local search's best find on its own: its score, and the sentence in it that is closest to the line.</summary>
    public (double Score, Sentence Sentence) Best(string line)
    {
        var best = Hits(line).MaxBy(h => h.Score);
        var asked = _embedder.Embed(line);
        return (best.Score, _ofPassage[best.Passage].MaxBy(s => Dot(asked, _embedder.Embed(s.Text)))!);
    }

    /// <summary>The score of each project for a line: that of its best passage.</summary>
    public Dictionary<string, double> ProjectScores(string line) =>
        Hits(line).Where(h => _passages[h.Passage].Source.Kind == SearchHintKind.Project)
            .GroupBy(h => _passages[h.Passage].Source.Id).ToDictionary(g => g.Key, g => g.Max(h => h.Score));

    private Hit[] Hits(string line)
    {
        var asked = _embedder.Embed(line);
        var words = _words.Score(line);
        return _passages.Select((_, i) =>
        {
            var meaning = Math.Max(0, Dot(asked, _vectors[i]));
            return new Hit(i, meaning, words[i], (0.8 * meaning) + (0.2 * Math.Tanh(words[i] / 5))); // As in RecordSearch.
        }).ToArray();
    }

    private static double Dot(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-Z0-9""])")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\*\*|`")]
    private static partial Regex Marks();
}
