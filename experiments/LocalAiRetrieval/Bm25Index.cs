using System.Text.RegularExpressions;

namespace OnRecord.LocalAi;

/// <summary>
/// Technical-token-aware Okapi BM25 retriever over passages.
/// Preserves symbols like <c>c#</c>, <c>.net</c>, <c>t-sql</c>, <c>asp.net</c>, splits hyphenated words so
/// <c>feature-flag</c> matches <c>feature flags</c>, strips plural suffixes accurately (<c>databases</c> -> <c>database</c>,
/// <c>processes</c> -> <c>process</c>), and ignores the record owner's name dynamically from <c>Profile.Name</c>.
/// </summary>
internal sealed partial class Bm25Index : IRecordRetriever
{
    private const float K1 = 1.5f;
    private const float B = 0.75f;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "been", "by", "can", "could", "did", "do", "does",
        "for", "from", "had", "has", "have", "how", "i", "in", "into", "is", "it", "its", "me", "of",
        "on", "or", "our", "out", "she", "he", "so", "that", "the", "their", "them", "they", "this",
        "to", "up", "was", "we", "were", "what", "when", "where", "which", "who", "why", "will",
        "with", "would", "you", "your", "experience", "work", "worked", "using", "used", "use",
        "any", "about", "there", "some", "one", "project", "projects", "skill", "role",
    };

    private readonly RecordPassage[] _passages;
    private readonly Dictionary<string, int>[] _termFreqs;
    private readonly int[] _docLengths;
    private readonly float _avgDocLength;
    private readonly Dictionary<string, float> _idf;
    private readonly string? _profileName;
    private readonly string? _firstName;

    public string Name { get; }

    public Bm25Index(RecordPassage[] passages, string? profileName = null, string name = "BM25")
    {
        Name = name;
        _passages = passages;
        _profileName = string.IsNullOrWhiteSpace(profileName) ? null : profileName.Trim();
        _firstName = _profileName?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

        _termFreqs = new Dictionary<string, int>[passages.Length];
        _docLengths = new int[passages.Length];
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        long totalLen = 0;

        for (var i = 0; i < passages.Length; i++)
        {
            var tokens = Tokenize(passages[i].Text, _profileName, _firstName);
            _docLengths[i] = tokens.Count;
            totalLen += tokens.Count;
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                tf[token] = tf.GetValueOrDefault(token) + 1;
            }

            _termFreqs[i] = tf;
            foreach (var term in tf.Keys)
            {
                docFreq[term] = docFreq.GetValueOrDefault(term) + 1;
            }
        }

        _avgDocLength = passages.Length == 0 ? 1f : MathF.Max(1f, (float)totalLen / passages.Length);
        _idf = new Dictionary<string, float>(docFreq.Count, StringComparer.Ordinal);
        var n = passages.Length;
        foreach (var (term, df) in docFreq)
        {
            _idf[term] = MathF.Log(1f + (n - df + 0.5f) / (df + 0.5f));
        }
    }

    public IReadOnlyList<(int PassageIndex, float Score)> SearchPassages(string query, int limit)
    {
        var queryTokens = Tokenize(query, _profileName, _firstName).Distinct(StringComparer.Ordinal).ToArray();
        if (queryTokens.Length == 0)
        {
            return [];
        }

        var scored = new List<(int Index, float Score)>();
        for (var i = 0; i < _passages.Length; i++)
        {
            var tf = _termFreqs[i];
            float score = 0;
            var dlNorm = 1f - B + B * (_docLengths[i] / _avgDocLength);
            foreach (var token in queryTokens)
            {
                if (!tf.TryGetValue(token, out var freq) || !_idf.TryGetValue(token, out var idf))
                {
                    continue;
                }

                score += idf * (freq * (K1 + 1f)) / (freq + K1 * dlNorm);
            }

            if (score > 0)
            {
                scored.Add((i, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => _passages[x.Index].Id, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();
    }

    public IReadOnlyList<RetrievalLead> Search(string query, int limit) =>
        SearchPassages(query, _passages.Length)
            .Select(x => new RetrievalLead(_passages[x.PassageIndex].Kind, _passages[x.PassageIndex].Id, x.Score))
            .DistinctBy(h => (h.Kind, h.Id))
            .Take(limit)
            .ToArray();

    internal static List<string> Tokenize(string text, string? profileName = null, string? firstName = null)
    {
        var cleaned = text;
        if (!string.IsNullOrWhiteSpace(profileName))
        {
            // Strip the full owner name (and possessive form) dynamically without dropping ordinary words like "sample".
            cleaned = Regex.Replace(cleaned, $@"\b{Regex.Escape(profileName)}(?:'s|’s)?\b", " ", RegexOptions.IgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(firstName) && firstName.Length >= 3)
        {
            cleaned = Regex.Replace(cleaned, $@"\b{Regex.Escape(firstName)}(?:'s|’s)?\b", " ", RegexOptions.IgnoreCase);
        }

        var result = new List<string>();
        foreach (Match match in TokenPattern().Matches(cleaned.ToLowerInvariant()))
        {
            var raw = match.Value.Trim('.');
            if (raw.Length == 0 || StopWords.Contains(raw))
            {
                continue;
            }

            if (raw.Contains('-'))
            {
                // Keep exact compound (e.g. "t-sql") AND emit hyphen-split parts (e.g. "feature-flag" -> "feature", "flag").
                result.Add(raw);
                foreach (var part in raw.Split('-', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.Length >= 2 && !StopWords.Contains(part))
                    {
                        result.Add(Stem(part));
                    }
                }
            }
            else
            {
                result.Add(Stem(raw));
            }
        }

        return result;
    }

    internal static string Stem(string token)
    {
        if (token.Length <= 3 || token.Contains('#') || token.Contains('+') || token.Contains('.'))
        {
            return token;
        }

        if (token.EndsWith("ies", StringComparison.Ordinal) && token.Length > 4)
        {
            return token[..^3] + "y";
        }

        if (token.EndsWith("ing", StringComparison.Ordinal) && token.Length > 5)
        {
            return token[..^3];
        }

        if (token.EndsWith("ed", StringComparison.Ordinal) && token.Length > 4)
        {
            return token[..^2];
        }

        // Only strip "es" after sibilants where English adds -es (processes -> process, boxes -> box, matches -> match).
        // Otherwise strip just trailing "s" (databases -> database, services -> service, messages -> message).
        if (token.EndsWith("es", StringComparison.Ordinal) && token.Length > 4)
        {
            var stemWithoutEs = token[..^2];
            if (stemWithoutEs.EndsWith("ss", StringComparison.Ordinal)
                || stemWithoutEs.EndsWith("sh", StringComparison.Ordinal)
                || stemWithoutEs.EndsWith("ch", StringComparison.Ordinal)
                || stemWithoutEs.EndsWith('x')
                || stemWithoutEs.EndsWith('z'))
            {
                return stemWithoutEs;
            }

            return token[..^1];
        }

        if (token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal) && token.Length > 3)
        {
            return token[..^1];
        }

        return token;
    }

    [GeneratedRegex(@"[a-z0-9]+(?:[+#][a-z0-9]*|\.[a-z0-9]+|-[a-z0-9]+)*|\.[a-z][a-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex TokenPattern();
}

/// <summary>
/// Exact reproduction of the #137 binary-vector word-overlap control for apples-to-apples benchmarking.
/// </summary>
internal sealed partial class WordOverlapIndex : IRecordRetriever
{
    private readonly (RecordPassage Passage, float[] Vector)[] _index;
    private readonly Dictionary<string, int> _vocab;

    public string Name => "Word Overlap baseline";

    public WordOverlapIndex(RecordPassage[] passages)
    {
        _vocab = passages.SelectMany(s => Words(s.Text)).Distinct().Index()
            .ToDictionary(pair => pair.Item, pair => pair.Index);
        _index = passages.Select(p => (p, Encode(p.Text))).ToArray();
    }

    public IReadOnlyList<RetrievalLead> Search(string query, int limit)
    {
        var q = Encode(query);
        return _index
            .Select(row => new RetrievalLead(row.Passage.Kind, row.Passage.Id, Dot(q, row.Vector)))
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Id, StringComparer.Ordinal)
            .DistinctBy(hit => (hit.Kind, hit.Id))
            .Take(limit)
            .ToArray();
    }

    private float[] Encode(string text)
    {
        var words = Words(text).ToArray();
        var vector = new float[_vocab.Count];
        if (words.Length == 0)
        {
            return vector;
        }

        var weight = 1f / MathF.Sqrt(words.Length);
        foreach (var word in words)
        {
            if (_vocab.TryGetValue(word, out var index))
            {
                vector[index] = weight;
            }
        }

        return vector;
    }

    private static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(text.ToLowerInvariant()).Select(m => m.Value).Distinct();

    private static float Dot(float[] left, float[] right)
    {
        float sum = 0;
        for (var i = 0; i < left.Length; i++)
        {
            sum += left[i] * right[i];
        }

        return sum;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.Compiled)]
    private static partial Regex WordPattern();
}
