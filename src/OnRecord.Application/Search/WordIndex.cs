using System.Text.RegularExpressions;

namespace OnRecord.Application.Search;

/// <summary>
/// Scores texts by the words they share with a question (Okapi BM25): a rare word counts for more than a common one, and a
/// match in a short text for more than one in a long text. Names such as "C#", ".NET" and "T-SQL" stay whole, plurals and
/// simple endings are dropped, and the person's own name is ignored, because every question can hold it.
/// </summary>
internal sealed partial class WordIndex
{
    private const double K1 = 1.5;
    private const double B = 0.75;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "been", "by", "can", "could", "did", "do", "does",
        "for", "from", "had", "has", "have", "how", "i", "in", "into", "is", "it", "its", "me", "of",
        "on", "or", "our", "out", "she", "he", "so", "that", "the", "their", "them", "they", "this",
        "to", "up", "was", "we", "were", "what", "when", "where", "which", "who", "why", "will",
        "with", "would", "you", "your", "experience", "work", "worked", "using", "used", "use",
        "any", "about", "there", "some", "one", "project", "projects", "skill", "role",
    };

    private readonly Regex? _personName;
    private readonly Dictionary<string, int>[] _counts;
    private readonly double[] _lengthFactors;
    private readonly Dictionary<string, double> _weights = new(StringComparer.Ordinal);

    public WordIndex(IReadOnlyList<string> texts, string personName)
    {
        // The full name, and the first name on its own, with or without a possessive ending.
        var names = personName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length > 0)
        {
            var full = string.Join(@"\s+", names.Select(Regex.Escape));
            var first = names[0].Length >= 3 ? "|" + Regex.Escape(names[0]) : "";
            _personName = new Regex($@"\b(?:{full}{first})(?:['’]s)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        var words = texts.Select(Words).ToArray();
        _counts = words.Select(w => w.CountBy(x => x, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal)).ToArray();
        var averageLength = words.Length == 0 ? 1 : Math.Max(1, words.Average(w => w.Count));
        _lengthFactors = words.Select(w => K1 * (1 - B + (B * w.Count / averageLength))).ToArray();
        foreach (var (word, texts1) in _counts.SelectMany(c => c.Keys).CountBy(w => w, StringComparer.Ordinal))
        {
            _weights[word] = Math.Log(1 + ((texts.Count - texts1 + 0.5) / (texts1 + 0.5)));
        }
    }

    /// <summary>One score per text, in the order the texts were given. 0 means no word in common.</summary>
    public double[] Score(string question)
    {
        var asked = Words(question).Distinct(StringComparer.Ordinal).Where(_weights.ContainsKey).ToArray();
        return _counts
            .Select((counts, i) => asked.Sum(word =>
                counts.TryGetValue(word, out var count) ? _weights[word] * count * (K1 + 1) / (count + _lengthFactors[i]) : 0))
            .ToArray();
    }

    internal List<string> Words(string text)
    {
        var words = new List<string>();
        foreach (Match match in Token().Matches((_personName?.Replace(text, " ") ?? text).ToLowerInvariant()))
        {
            var token = match.Value;
            if (StopWords.Contains(token))
            {
                continue;
            }

            if (!token.Contains('-'))
            {
                words.Add(Stem(token));
                continue;
            }

            // "feature-flag" is kept whole and also split, so it matches "feature flags"; "t-sql" still matches itself.
            words.Add(token);
            words.AddRange(token.Split('-').Where(part => part.Length >= 2 && !StopWords.Contains(part)).Select(Stem));
        }

        return words;
    }

    internal static string Stem(string word)
    {
        if (word.Length <= 3 || word.AsSpan().IndexOfAny('#', '+', '.') >= 0)
        {
            return word;
        }

        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal))
        {
            return word[..^3] + "y";
        }

        if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal))
        {
            return word[..^3];
        }

        if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal))
        {
            return word[..^2];
        }

        // "processes" loses "es", "databases" only the "s".
        if (word.Length > 4 && Regex.IsMatch(word, "(?:ss|sh|ch|x|z)es$", RegexOptions.CultureInvariant))
        {
            return word[..^2];
        }

        return word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[+#]+|[.-](?=[\p{L}\p{N}])[\p{L}\p{N}]+)*|\.\p{L}[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
