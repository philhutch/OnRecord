using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Chat;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.JobMatch.Related;

/// <summary>What the chat model picked for one line, all of it on record.</summary>
/// <param name="Roles">For a line that asks for years, the latest first.</param>
internal sealed record LinePicks(KindPicks Related, KindPicks Closest, IReadOnlyList<Role> Roles)
{
    /// <summary>Skills that the line's words matched, but that the chat model flagged as only close because the line names another product.</summary>
    public IReadOnlySet<string> Demoted { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>The skills and the sentence of one kind, related or closest.</summary>
internal sealed record KindPicks(IReadOnlyList<Skill> Skills, RecordSentence? Sentence);

/// <summary>
/// Reads the chat model's answer. It can only point to what is on record: a name or number that isn't there is dropped, and so is
/// anything else that <c>docs/job-match.md</c> ("What happens to a line") doesn't let through.
/// </summary>
internal sealed partial class RelatedPicks
{
    private const int SkillsPerKind = 2;
    internal const int RolesPerLine = 3;

    private readonly Dictionary<string, Skill> _skills;
    private readonly Dictionary<string, Role> _roles;
    private readonly IReadOnlyList<RecordSentence> _sentences;

    public RelatedPicks(KnowledgeBase knowledge, IReadOnlyList<RecordSentence> sentences)
    {
        _skills = knowledge.Skills.SelectMany(s => s.Names.Select(n => (Name: n.Trim(), Skill: s)))
            .GroupBy(x => x.Name, x => x.Skill, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _roles = knowledge.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _sentences = sentences;
    }

    /// <summary>
    /// The picks for each line, in the order of the lines. Null for a line that the answer doesn't have an entry for. It is null for all of
    /// them when the answer was cut off, refused or can't be read, because an entry in it could lack a part without anything to show it.
    /// </summary>
    public LinePicks?[] Read(ChatModelReply reply, IReadOnlyList<AskedLine> lines)
    {
        var picks = new LinePicks?[lines.Count];
        var calls = reply.ToolCalls.Where(c => c.Name == RelatedWorkPrompt.ToolName).Select(c => EntriesIn(c.Arguments)).ToList();
        if (reply.StopReason is ChatStopReason.TooLong or ChatStopReason.Refused || calls.Contains(null))
        {
            return picks;
        }

        var answered = new HashSet<int>();
        foreach (var entry in calls.SelectMany(entries => entries!))
        {
            // The first answer for a line counts.
            if (entry.ValueKind == JsonValueKind.Object && NumberIn(entry, "line") is { } number && number >= 1 && number <= lines.Count && answered.Add(number))
            {
                picks[number - 1] = PicksIn(entry, lines[number - 1]);
            }
        }

        return picks;
    }

    /// <summary>Whether a line asks for a number of years, or years of experience: "5+ yrs", "ten or more years", "a decade of", but not "the fiscal year".</summary>
    internal static bool AsksForYears(string line) => Years().IsMatch(PostingText.WordsOf(line));

    private LinePicks? PicksIn(JsonElement entry, AskedLine line)
    {
        if (!IsReadable(entry))
        {
            return null;
        }

        // What is named both ways counts as closest. Skills the words already matched can move to closest only when explicitly named in only_closest.
        var matched = line.Found.Places.Select(p => p.Skill).ToHashSet(StringComparer.Ordinal);
        var demoted = SkillsIn(entry, "only_closest").Where(s => matched.Contains(s.Name)).ToList();
        var extraClosest = SkillsIn(entry, "closest").Where(s => !matched.Contains(s.Name)).ToList();
        var related = SkillsIn(entry, "related").Where(s => !matched.Contains(s.Name) && !extraClosest.Contains(s)).ToList();
        var closest = demoted.Concat(extraClosest.Take(SkillsPerKind)).Distinct().ToList();
        var closestSentence = SentenceIn(entry, "closest");
        var relatedSentence = SentenceIn(entry, "related");

        // The dates of a role beside something else that was picked would read as the years spent on that.
        var isOnlyPick = related.Count == 0 && closest.Count == 0 && relatedSentence is null && closestSentence is null;
        var roles = isOnlyPick && AsksForYears(line.Text) ? TextsIn(entry, "roles").Select(id => _roles.GetValueOrDefault(id)).OfType<Role>().Distinct() : [];
        return new LinePicks(
            new KindPicks([.. related.Take(SkillsPerKind)], relatedSentence == closestSentence ? null : relatedSentence),
            new KindPicks(closest, closestSentence),
            [.. roles.OrderByDescending(r => r.Start).Take(RolesPerLine)])
        {
            Demoted = demoted.Select(s => s.Name).ToHashSet(StringComparer.Ordinal),
        };
    }

    private IEnumerable<Skill> SkillsIn(JsonElement entry, string kind) =>
        TextsIn(entry, kind).Select(SkillNamed).OfType<Skill>().Distinct();

    /// <summary>The model sometimes copies more than the name, such as "Bicep (other names: ...)".</summary>
    private Skill? SkillNamed(string name) =>
        _skills.GetValueOrDefault(name) ?? _skills.GetValueOrDefault(name.Split(" (", 2)[0].Trim(' ', '"'));

    /// <summary>
    /// The sentence that an entry names. It names it twice, by its number and its first words, because the number is sometimes the one of
    /// the sentence next to it. Then the words decide, if exactly one sentence starts that way.
    /// </summary>
    private RecordSentence? SentenceIn(JsonElement entry, string kind)
    {
        var number = NumberIn(entry, kind + "_sentence");
        var starts = PostingText.WordsOf(TextIn(entry, kind + "_starts") ?? "");
        var numbered = _sentences.FirstOrDefault(s => s.Number == number);
        if (string.IsNullOrWhiteSpace(starts) || numbered?.Words.StartsWith(starts, StringComparison.Ordinal) == true)
        {
            return numbered;
        }

        var starting = _sentences.Where(s => s.Words.StartsWith(starts, StringComparison.Ordinal)).Take(2).ToList();
        return starting.Count == 1 ? starting[0] : null;
    }

    /// <summary>The entries of one call, or null when there is no list of them. A model sometimes sends the list as text.</summary>
    private static List<JsonElement>? EntriesIn(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("lines", out var lines))
        {
            return null;
        }

        if (lines.ValueKind == JsonValueKind.String)
        {
            try
            {
                using var parsed = JsonDocument.Parse(lines.GetString()!);
                lines = parsed.RootElement.Clone();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return lines.ValueKind == JsonValueKind.Array ? [.. lines.EnumerateArray()] : null;
    }

    /// <summary>Whether every part that an entry has can be read. One that can't was meant to say something, so the line isn't an empty one.</summary>
    private static bool IsReadable(JsonElement entry) =>
        entry.EnumerateObject().All(part => part.Name switch
        {
            "related" or "closest" or "only_closest" or "roles" => part.Value.ValueKind is JsonValueKind.Null or JsonValueKind.String
                || (part.Value.ValueKind == JsonValueKind.Array && part.Value.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)),
            "related_sentence" or "closest_sentence" => NumberIn(entry, part.Name) is not null
                || part.Value.ValueKind == JsonValueKind.Null || part.Value is { ValueKind: JsonValueKind.String } text && text.GetString()!.Length == 0,
            "related_starts" or "closest_starts" => part.Value.ValueKind is JsonValueKind.Null or JsonValueKind.String,
            _ => true,
        });

    private static int? NumberIn(JsonElement entry, string part) =>
        !entry.TryGetProperty(part, out var value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number
        : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out number) ? number
        : null;

    private static string? TextIn(JsonElement entry, string part) => TextsIn(entry, part).FirstOrDefault();

    private static IEnumerable<string> TextsIn(JsonElement entry, string part) =>
        !entry.TryGetProperty(part, out var value) ? []
        : (value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Repeat(value, 1))
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString()!.Trim(' ', '"'))
            .Where(x => x.Length > 0);

    // On PostingText.WordsOf, where "5+ yrs" stays as it is and "3-5 years" is "3 5 years".
    [GeneratedRegex(
        @" (?:(?:\+?\d{1,2}\+?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|fifteen|twenty|several|many|multiple|a few)(?: (?:\+|plus|or|to|more|full|solid|\d{1,2}\+?|three|four|five|six|seven|eight|ten)){0,3} (?:years?|yrs?|yoe)\+?|\+?\d{1,2}\+?(?:years?|yrs?|yoe)\+?|(?:a|one|two|three) (?:\w+ )?decades?\+? (?:of|in|or|plus|with|working|experience)|decades of|(?:years?|yrs?) of|years (?:\w+ ){0,2}experience|(?:at least|minimum|over|than) a year) ")]
    private static partial Regex Years();
}
