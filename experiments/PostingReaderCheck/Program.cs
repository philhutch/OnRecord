// Reads many real postings from a public set and counts what the reader does with their lines. It prints only totals and
// lines that several postings share, never a posting: check <jsonl file> <lines to list>
using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;

var postings = File.ReadLines(args[0]).Select(l => JsonSerializer.Deserialize<string>(l)!).ToList();
var top = int.Parse(args[1]);

// The skills of a made-up person, so that "names a skill on record" means something.
string[] skills = [" c# ", " net ", " sql server ", " t sql ", " azure sql ", " entity framework ", " oauth ", " openid connect ", " kubernetes ", " clean architecture "];
bool Names(string text) => skills.Any(PostingText.WordsOf(text).Contains);

int none = 0, tooMany = 0, requirements = 0, skipped = 0, failed = 0;
var asked = new Tally();
var left = new Tally();
var headings = new Tally();
var watch = System.Diagnostics.Stopwatch.StartNew();
double slowest = 0;

// Without bullets and Markdown, as a browser copies a list, the same lines should count.
long kept = 0, lost = 0, extra = 0;
var lostLines = new Tally();
var extraLines = new Tally();

foreach (var posting in postings)
{
    PostingRequirements read;
    var before = watch.Elapsed.TotalMilliseconds;
    try
    {
        read = PostingReader.Read(posting, Names);
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAILED: {ex.GetType().Name}");
        continue;
    }

    slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds - before);
    none += read.Requirements.Count == 0 ? 1 : 0;
    tooMany += read.Requirements.Count > 60 ? 1 : 0;
    requirements += read.Requirements.Count;
    skipped += read.Skipped.Count;
    asked.Add(read.Requirements.Select(r => r.Text));
    left.Add(read.Skipped);

    var lines = PostingText.Lines(posting);
    headings.Add(Enumerable.Range(0, lines.Count)
        .Select(i => (lines[i].Text, Heading: PostingHeading.Of(lines, i, Names)))
        .Where(h => h.Heading is { HasText: false })
        .Select(h => h.Heading is { Kind: SectionKind.Other, IsKnown: false } && Regex.IsMatch(h.Text, "^(about|why|life at|working at|what is|who is) ", RegexOptions.IgnoreCase)
            ? "Other*: about a name"
            : $"{h.Heading!.Value.Kind}{(h.Heading.Value.IsKnown ? "" : "*")}: {h.Text}"));

    if (lines.Any(l => l.IsBullet))
    {
        var bare = PostingReader.Read(string.Join('\n', lines.Select(l => l.Text)), Names);
        var with = read.Requirements.Select(r => r.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var without = bare.Requirements.Select(r => r.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
        kept += with.Count(without.Contains);
        lost += with.Count(t => !without.Contains(t));
        extra += without.Count(t => !with.Contains(t));
        lostLines.Add(with.Where(t => !without.Contains(t)));
        extraLines.Add(without.Where(t => !with.Contains(t)));
    }
}

double n = postings.Count;
Console.WriteLine($"{postings.Count} postings, {failed} failed, {watch.Elapsed.TotalMilliseconds / n:0.0} ms each, the slowest {slowest:0} ms");
Console.WriteLine($"no requirements: {none / n:P1}; more than 60: {tooMany / n:P1}; on average {requirements / n:0.0} requirement lines and {skipped / n:0.0} skipped");
Console.WriteLine($"without bullets: {kept} lines the same, {lost} lost, {extra} extra");
headings.Print("HEADINGS (* = not in the lists)", top, minimum: 4);
asked.Print("REQUIREMENTS", top, minimum: 4);
left.Print("SKIPPED", top, minimum: 4);
lostLines.Print("LOST WITHOUT BULLETS", top / 3, minimum: 3);
extraLines.Print("EXTRA WITHOUT BULLETS", top / 3, minimum: 3);

sealed class Tally
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    public void Add(IEnumerable<string> lines)
    {
        // No line that could hold contact details, even though the sets are public.
        foreach (var line in lines.Where(l => !Regex.IsMatch(l, @"@|\d{5}|http|www|t\.me|telegram|skype|viber|whatsapp|linkedin|\.com", RegexOptions.IgnoreCase))
            .Select(l => Regex.Replace(l.Trim().ToLowerInvariant(), @"[\s\p{P}\p{So}-[:#/+*]]+", " ").Trim()).Where(l => l.Length is > 0 and <= 70).Distinct())
        {
            _counts[line] = _counts.GetValueOrDefault(line) + 1;
        }
    }

    public void Print(string title, int count, int minimum)
    {
        Console.WriteLine($"--- {title}");
        foreach (var row in _counts.Where(c => c.Value >= minimum).OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Take(count).Chunk(6))
        {
            Console.WriteLine(string.Join(" | ", row.Select(c => $"{c.Value} {TranscriptRedactor.Redact(c.Key)}")));
        }
    }
}
