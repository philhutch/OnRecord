using System.Text.Json;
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
/// is reworded so far that it shares almost no words with that project. It can't tell that a sentence about the right
/// project gets a detail wrong.
/// </remarks>
internal sealed class RecordWording
{
    /// <summary>One shared word can be a coincidence, so an answer needs at least this many to be about a project.</summary>
    private const int MinWords = 2;

    /// <summary>An opened project is a source when it accounts for at least this share of what the best one does.</summary>
    private const double SourceShare = 1.0 / 3;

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

    private readonly Dictionary<string, HashSet<string>> _projects;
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
        var backed = words.Where(returned.Contains).Sum(Weight);
        words.ExceptWith(returned);

        var (id, weight) = _projects
            .Select(p => (p.Key, Shared: words.Where(p.Value.Contains).ToList()))
            .Where(p => p.Shared.Count >= MinWords)
            .Select(p => (p.Key, Weight: p.Shared.Sum(Weight)))
            .OrderByDescending(p => p.Weight)
            .FirstOrDefault();
        return id is not null && weight > backed ? id : null;
    }

    /// <summary>Which of the <paramref name="opened"/> projects the answer draws on.</summary>
    public IReadOnlySet<string> ProjectsBehind(string answer, IReadOnlyCollection<string> opened)
    {
        var words = Words(answer);
        words.ExceptWith(_neutral);
        var weights = opened.ToDictionary(
            id => id,
            id => words.Where(_projects[id].Contains).Sum(Weight) + _shortSkills[id].Where(s => Names(answer, s)).Sum(ShortSkillWeight),
            StringComparer.Ordinal);
        var best = weights.Values.DefaultIfEmpty(0).Max();
        return weights.Where(w => w.Value > 0 && w.Value >= best * SourceShare).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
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
                if (!CommonWords.Contains(word))
                {
                    words.Add(word.Length > 3 && word[^1] == 's' && word[^2] != 's' ? word[..^1] : word);
                }
            }

            start = -1;
        }

        return words;
    }

    /// <summary>Whether the answer names a skill, in the skill's own capitals: "Go" is a language, "go" usually isn't.</summary>
    private static bool Names(string answer, string skill) =>
        TermMatcher.IndexesOfTerm(answer, skill).Any(i => string.CompareOrdinal(answer, i, skill.Trim(), 0, skill.Trim().Length) == 0);

    private double Weight(string word) => WeightOf(_projectsUsing.GetValueOrDefault(word));

    private double ShortSkillWeight(string skill) => WeightOf(_shortSkills.Values.Count(s => s.Contains(skill, StringComparer.Ordinal)));

    private double WeightOf(int projectsUsing) => Math.Log(1 + ((double)_projects.Count / Math.Max(1, projectsUsing)));
}
