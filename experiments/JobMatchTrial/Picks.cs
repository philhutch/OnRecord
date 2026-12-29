using System.Text.Json;

namespace JobMatchTrial;

/// <summary>One row of related work, after the code's checks: skills, a sentence, or both.</summary>
internal sealed record Row(bool Closest, string[] Skills, Sentence? Sentence);

/// <summary>What one line gets on the page.</summary>
internal sealed record LinePicks(Row[] Rows, string? Role);

/// <summary>
/// Turns the chat model's answer into rows, by the rules in docs/job-match.md ("What happens to a line"). A name or number that
/// isn't on the list is dropped, and so is a skill that the line already matched. What is named both ways counts as closest.
/// </summary>
internal sealed class Picks
{
    private readonly Dictionary<int, LinePicks> _lines = [];

    public Picks(TrialRecord record, IReadOnlyList<string> posting, IReadOnlyList<string> lines, Reads reads, JsonElement? answer)
    {
        var shown = reads == Reads.Shortlist ? posting.SelectMany(record.Pick).Select(s => s.Number).ToHashSet() : null;
        var skills = record.Knowledge.Skills.SelectMany(s => s.Names.Select(n => (Name: n, Skill: s.Name)))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Skill, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in Entries(answer))
        {
            if (entry.ValueKind != JsonValueKind.Object || Number(entry, "line") is not { } number || number < 1 || number > lines.Count || _lines.ContainsKey(number))
            {
                Dropped++;
                continue;
            }

            var matched = record.Matched(lines[number - 1]);
            string[] Skills(string name)
            {
                // The model sometimes copies the whole entry, such as "Bicep (also: ...)". The name is what comes before the bracket.
                var given = Names(entry, name).Select(n => skills.ContainsKey(n) ? n : n.Split(" (")[0]).ToArray();
                var known = given.Where(skills.ContainsKey).Select(n => skills[n]).Where(s => !matched.Contains(s)).Distinct().ToArray();
                Dropped += given.Length - known.Length;
                return known;
            }

            Sentence? Sentence(string kind)
            {
                var number = Number(entry, kind + "_sentence");
                var starts = Names(entry, kind + "_starts").FirstOrDefault()?.Trim(' ', '"', '.', '…');
                if (number is null && string.IsNullOrEmpty(starts))
                {
                    return null;
                }

                // The model names a sentence twice, because it sometimes gives the number of the one next to it. Then its words decide.
                var sent = record.Sentences.Where(s => shown is null || shown.Contains(s.Number)).ToArray();
                var found = sent.FirstOrDefault(s => s.Number == number);
                if (!string.IsNullOrEmpty(starts) && found?.Text.StartsWith(starts, StringComparison.OrdinalIgnoreCase) != true)
                {
                    var same = sent.Where(s => s.Text.StartsWith(starts, StringComparison.OrdinalIgnoreCase)).ToArray();
                    found = same.Length == 1 ? same[0] : null;
                    Corrected += found is null ? 0 : 1;
                }

                Dropped += found is null ? 1 : 0;
                return found;
            }

            var closest = Skills("closest");
            var related = Skills("related").Except(closest).Take(2).ToArray();
            closest = closest.Take(2).ToArray();
            var closestSentence = Sentence("closest");
            var relatedSentence = Sentence("related");
            relatedSentence = relatedSentence == closestSentence ? null : relatedSentence;

            var rows = new List<Row>();
            if (related.Length > 0 || relatedSentence is not null)
            {
                rows.Add(new Row(false, related, relatedSentence));
            }

            if (closest.Length > 0 || closestSentence is not null)
            {
                rows.Add(new Row(true, closest, closestSentence));
            }

            var role = entry.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            if (string.IsNullOrWhiteSpace(role) || !lines[number - 1].Contains("year", StringComparison.OrdinalIgnoreCase))
            {
                role = null;
            }
            else if (record.Knowledge.Roles.All(x => x.Id != role))
            {
                Dropped++;
                role = null;
            }

            _lines[number] = new LinePicks([.. rows], role);
        }
    }

    /// <summary>How many names, numbers and entries the checks dropped.</summary>
    public int Dropped { get; private set; }

    /// <summary>How many sentences had another number than their first words say.</summary>
    public int Corrected { get; private set; }

    public LinePicks this[int number] => _lines.GetValueOrDefault(number) ?? new LinePicks([], null);

    private static IEnumerable<JsonElement> Entries(JsonElement? answer)
    {
        if (answer is not { ValueKind: JsonValueKind.Object } a || !a.TryGetProperty("lines", out var lines))
        {
            return [];
        }

        // A model sometimes sends a list as a JSON string.
        if (lines.ValueKind == JsonValueKind.String)
        {
            try
            {
                lines = JsonDocument.Parse(lines.GetString()!).RootElement;
            }
            catch (JsonException)
            {
                return [];
            }
        }

        return lines.ValueKind == JsonValueKind.Array ? lines.EnumerateArray() : [];
    }

    private static int? Number(JsonElement entry, string name) =>
        !entry.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n
        : v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s) ? s
        : null;

    private static IEnumerable<string> Names(JsonElement entry, string name) =>
        !entry.TryGetProperty(name, out var v) ? []
        : v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim(' ', '"'))
        : v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? [v.GetString()!.Trim(' ', '"')]
        : [];
}
