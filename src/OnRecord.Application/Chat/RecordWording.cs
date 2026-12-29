using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Queries;
using OnRecord.Application.Text;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// Tells which projects an answer's own words come from, by comparing them with the words each project uses.
/// Deterministic: no model is asked. A word few projects use counts for more than one most of them use, so "fallback
/// font" points to one project while "customers" hardly points anywhere.
/// </summary>
/// <remarks>
/// It compares words, not meaning. It can tell that an answer describes a project nobody looked up, unless the answer
/// is reworded so far that it shares almost no words with that project, and that a sentence credits a project it names
/// with another project's work. It can't tell that a sentence about the right project gets a detail wrong.
/// </remarks>
internal sealed partial class RecordWording
{
    /// <summary>One shared word can be a coincidence, so an answer needs at least this many to be about a project.</summary>
    private const int MinWords = 2;

    /// <summary>An opened project is a source when its own words account for at least this share of what the best one does.</summary>
    private const double SourceShare = 1.0 / 5;

    /// <summary>
    /// Projects about similar work share words, so a sentence counts as miscredited only when another project explains it
    /// this many times better than the one it names.
    /// </summary>
    private const double MiscreditMargin = 2;

    /// <summary>Words that say nothing about which project a sentence is about.</summary>
    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "about", "across", "after", "all", "also", "and", "another", "any", "are", "around", "because", "been", "before",
        "being", "between", "both", "but", "can", "could", "did", "directly", "does", "during", "each", "for", "from",
        "had", "has", "have", "her", "him", "his", "how", "into", "its", "more", "most", "not", "one", "only", "other",
        "out", "over", "own", "project", "rather", "she", "since", "some", "such", "than", "that", "the", "their", "them",
        "then", "there", "these", "they", "this", "those", "through", "too", "two", "under", "until", "used", "using",
        "very", "was", "well", "were", "what", "when", "where", "which", "while", "who", "why", "will", "with", "within",
        "without", "work", "worked", "working", "would", "you", "your",
    };

    private readonly Dictionary<string, string> _titles;
    private readonly Dictionary<string, HashSet<string>> _titleWords;
    private readonly Dictionary<string, HashSet<string>> _projects;
    private readonly Dictionary<string, HashSet<string>> _summaries;
    private readonly Dictionary<string, int> _projectsUsing;
    private readonly Dictionary<string, IReadOnlyList<string>> _shortSkills;
    private readonly HashSet<string> _neutral;

    public RecordWording(KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _projects = knowledge.Projects.ToDictionary(
            p => p.Id,
            p => Words(string.Join('\n', [p.Title, p.Summary, p.Story, .. p.Skills, $"{p.Start} {p.End}"])),
            StringComparer.Ordinal);
        _summaries = knowledge.Projects.ToDictionary(p => p.Id, p => Words($"{p.Title}\n{p.Summary}"), StringComparer.Ordinal);
        _titles = knowledge.Projects.ToDictionary(p => p.Id, p => p.Title, StringComparer.Ordinal);
        _titleWords = knowledge.Projects.ToDictionary(p => p.Id, p => Words(p.Title), StringComparer.Ordinal);
        _projectsUsing = _projects.Values.SelectMany(w => w).GroupBy(w => w, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        // "C#" and "Go" are too short to be compared as words, so the links look for them by name.
        _shortSkills = knowledge.Projects.ToDictionary(
            p => p.Id, IReadOnlyList<string> (p) => p.Skills.Where(s => Words(s).Count == 0).ToList(), StringComparer.Ordinal);

        // The person's name and the owner's stock replies can be in any answer.
        _neutral = Words(string.Join('\n',
            [knowledge.Profile.Name, knowledge.Policy.UnknownAnswer, .. knowledge.Policy.DeclinedTopics.Select(t => t.Response)]));
    }

    /// <summary>
    /// The project the answer describes although no lookup returned that wording, or null. <paramref name="returned"/>
    /// holds the words the lookups returned. A word the visitor's question used first counts like any other: a "yes" that
    /// repeats a claim from the question needs the same lookup as one the model words itself. An answer that draws more
    /// on what was returned than on the missing project passes: a few words in common with some other project are bound
    /// to happen.
    /// </summary>
    public string? ProjectNotLookedUp(string answer, IReadOnlySet<string> returned)
    {
        var words = Words(answer);
        words.ExceptWith(_neutral);
        return StrongerElsewhere(words, returned, _projects);
    }

    /// <summary>
    /// A sentence that credits one project, by its title, with what a lookup returned about another: the project it names
    /// and the one its words come from. Null when there is none. Looking up both projects is not enough to say that. A
    /// sentence that credits both is left alone, and so is what it says didn't happen.
    /// </summary>
    /// <param name="answer">The answer to check.</param>
    /// <param name="opened">The projects returned in full.</param>
    /// <param name="listed">The projects returned in a list, with only their title and summary.</param>
    public (string Named, string Source)? Miscredited(
        string answer, IReadOnlyCollection<string> opened, IReadOnlyCollection<string> listed)
    {
        var sources = opened.Select(id => KeyValuePair.Create(id, _projects[id]))
            .Concat(listed.Except(opened, StringComparer.Ordinal).Select(id => KeyValuePair.Create(id, _summaries[id])))
            .ToList();
        foreach (var sentence in SentenceEnd().Split(answer))
        {
            var asserted = Asserted(sentence);
            var named = WholeTitles(asserted, _titles.Keys).Select(t => t.Id).Distinct(StringComparer.Ordinal).ToList();
            if (named.Count != 1)
            {
                continue;
            }

            // The title itself is the claim, so it backs nothing.
            var words = Words(asserted);
            words.ExceptWith(_neutral);
            words.ExceptWith(_titleWords[named[0]]);
            if (StrongerElsewhere(words, _projects[named[0]], sources, MiscreditMargin) is { } source)
            {
                return (named[0], source);
            }
        }

        return null;
    }

    /// <summary>
    /// Where the text names one of these projects by its whole title. A title found only inside a longer one ("Order
    /// platform" in "Order platform migration") doesn't name its project; it still does where it also appears on its own.
    /// </summary>
    public IReadOnlyList<(string Id, int Start, int End)> WholeTitles(string text, IEnumerable<string> ids)
    {
        var spans = ids
            .SelectMany(id => TermMatcher.IndexesOfTerm(text, _titles[id]).Select(i => (Id: id, Start: i, End: i + _titles[id].Trim().Length)))
            .ToList();
        return spans
            .Where(a => !spans.Any(b => b.End - b.Start > a.End - a.Start && a.Start >= b.Start && a.End <= b.End))
            .ToList();
    }

    /// <summary>
    /// The projects the text describes, each with the first sentence that does: one whose words that project, of all those
    /// on record, accounts for best. Words of its title aren't enough for that: "This layer protects the storefront"
    /// needn't be about a "storefront access layer". A sentence two projects explain equally well describes neither.
    /// </summary>
    public IReadOnlyDictionary<string, (int Start, int End)> Described(string text)
    {
        var described = new Dictionary<string, (int Start, int End)>(StringComparer.Ordinal);
        foreach (var sentence in Sentence().Matches(text).Cast<Match>())
        {
            var words = Words(sentence.Value);
            words.ExceptWith(_neutral);
            var best = _projects
                .Select(p => (Id: p.Key, Shared: words.Where(p.Value.Contains).ToList()))
                .Where(p => p.Shared.Count >= MinWords)
                .Select(p => (p.Id, p.Shared, Weight: p.Shared.Sum(Weight)))
                .OrderByDescending(p => p.Weight)
                .Take(2)
                .ToList();
            if (best.Count > 0
                && (best.Count == 1 || best[0].Weight - best[1].Weight > 1e-9)
                && best[0].Shared.Except(_titleWords[best[0].Id]).Count() >= MinWords)
            {
                described.TryAdd(best[0].Id, (sentence.Index, sentence.Index + sentence.Length));
            }
        }

        return described;
    }

    /// <summary>
    /// The one of <paramref name="candidates"/> that accounts for more of the <paramref name="words"/> than
    /// <paramref name="backing"/> does times <paramref name="margin"/>, counting only words the backing lacks, or null.
    /// </summary>
    private string? StrongerElsewhere(
        IReadOnlySet<string> words,
        IReadOnlySet<string> backing,
        IEnumerable<KeyValuePair<string, HashSet<string>>> candidates,
        double margin = 1)
    {
        var backed = words.Where(backing.Contains).Sum(Weight);
        var rest = words.Where(w => !backing.Contains(w)).ToList();
        var (id, weight) = candidates
            .Select(p => (p.Key, Shared: rest.Where(p.Value.Contains).ToList()))
            .Where(p => p.Shared.Count >= MinWords)
            .Select(p => (p.Key, Weight: p.Shared.Sum(Weight)))
            .OrderByDescending(p => p.Weight)
            .FirstOrDefault();
        return id is not null && weight > backed * margin ? id : null;
    }

    /// <summary>
    /// Which projects the answer draws on: those it <paramref name="named"/>, from any lookup, then the
    /// <paramref name="opened"/> ones, strongest first. Each further project needs words of its own, not only ones that
    /// an earlier project already explains. When several explain the answer equally well, as with a bare "C#", those the
    /// visitor asked about are taken (<paramref name="askedAbout"/> picks them out), or all of them when the question
    /// names none.
    /// </summary>
    public IReadOnlyList<string> ProjectsBehind(
        string answer,
        IReadOnlyCollection<string> opened,
        IReadOnlyList<string> named,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> askedAbout)
    {
        var words = Words(answer);
        words.ExceptWith(_neutral);
        var left = opened.Union(named, StringComparer.Ordinal).ToDictionary(
            id => id,
            id => words.Where(_projects[id].Contains).Select(w => (Text: w, Weight: Weight(w)))
                .Concat(_shortSkills[id].Where(s => Names(answer, s)).Select(s => (Text: s, Weight: ShortSkillWeight(s))))
                .ToDictionary(w => w.Text, w => w.Weight, StringComparer.Ordinal),
            StringComparer.Ordinal);
        var enough = left.Values.Select(w => w.Values.Sum()).DefaultIfEmpty(0).Max() * SourceShare;

        var behind = new List<string>();
        Take(named);
        while (left.Count > 0)
        {
            var weights = left.ToDictionary(p => p.Key, p => p.Value.Values.Sum(), StringComparer.Ordinal);
            var best = weights.Values.Max();
            if (best <= 0 || best < enough)
            {
                break;
            }

            var strongest = opened.Where(id => weights.TryGetValue(id, out var weight) && best - weight < 1e-9).ToList();
            var asked = askedAbout(strongest);
            Take(asked.Count > 0 ? asked : strongest);
        }

        return behind;

        void Take(IReadOnlyList<string> ids)
        {
            behind.AddRange(ids);
            var explained = ids.SelectMany(id => left[id].Keys).ToHashSet(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                left.Remove(id);
            }

            foreach (var word in left.Values.SelectMany(w => w.Keys.Where(explained.Contains).Select(k => (w, k))).ToList())
            {
                word.w.Remove(word.k);
            }
        }
    }

    /// <summary>
    /// The words a lookup's result object holds, in the form the model was sent. The text the model itself put in the
    /// call and the result repeats (the skill it asked for, the requirements it listed) is left out: that isn't on record.
    /// </summary>
    public static HashSet<string> WordsReturned(object result)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        Collect(JsonSerializer.SerializeToElement(WithoutEcho(result), RecordJson.Options));
        return words;

        void Collect(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    words.UnionWith(Words(element.GetString()!));
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        Collect(item);
                    }

                    break;
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Collect(property.Value);
                    }

                    break;
            }
        }
    }

    private static object WithoutEcho(object result) => result switch
    {
        SkillEvidence evidence => evidence with { Query = "" },
        RequirementsMatch match => match with { Requirements = [.. match.Requirements.Select(r => r with { Requirement = "" })] },
        _ => result,
    };

    /// <summary>The distinct words worth comparing: lower case, three letters or more, without a plural "s".</summary>
    internal static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                start = start < 0 ? i : start;
                continue;
            }

            if (start >= 0 && i - start >= 3)
            {
                var word = text[start..i].ToLowerInvariant();
                var singular = word.Length > 3 && word[^1] == 's' && word[^2] != 's' ? word[..^1] : word;
                if (!CommonWords.Contains(word) && !CommonWords.Contains(singular))
                {
                    words.Add(singular);
                }
            }

            start = -1;
        }

        return words;
    }

    /// <summary>
    /// The part of a sentence that says something did happen. An opening phrase such as "No," or "Without a rewrite," is
    /// left out, and so is everything from the first "not" or "without" on: "Order search had no" of "Order search had no
    /// audit log" claims nothing, while "Order search got an audit log" of "... an audit log without a rewrite" does.
    /// </summary>
    private static string Asserted(string sentence)
    {
        var rest = OpeningDenial().Replace(sentence, "");
        var denial = Denial().Match(rest);
        return denial.Success ? rest[..denial.Index] : rest;
    }

    [GeneratedRegex(@"^(?:yes,\s*)?(?:(?:with\s+)?(?:no|not|without|unlike|instead|rather)\b[^,]*,\s*)+", RegexOptions.IgnoreCase)]
    private static partial Regex OpeningDenial();

    [GeneratedRegex(@"\b(?:no|not|never|none|neither|nor|without|unlike|cannot|rather\s+than|instead\s+of|\w+n['\u2019]t)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Denial();

    [GeneratedRegex(@"(?<=[.!?;])\s+")]
    private static partial Regex SentenceEnd();

    /// <summary>A sentence, or a line: an answer's headings and list items often have no full stop.</summary>
    [GeneratedRegex(@"\S(?:(?![.!?;]\s)[^\n])*[.!?;]?")]
    private static partial Regex Sentence();

    /// <summary>Whether the answer names a skill, in the skill's own capitals: "Go" is a language, "go" usually isn't.</summary>
    private static bool Names(string answer, string skill) =>
        TermMatcher.IndexesOfTerm(answer, skill).Any(i => string.CompareOrdinal(answer, i, skill.Trim(), 0, skill.Trim().Length) == 0);

    private double Weight(string word) => WeightOf(_projectsUsing.GetValueOrDefault(word));

    private double ShortSkillWeight(string skill) => WeightOf(_shortSkills.Values.Count(s => s.Contains(skill, StringComparer.Ordinal)));

    private double WeightOf(int projectsUsing) => Math.Log(1 + ((double)_projects.Count / Math.Max(1, projectsUsing)));
}
