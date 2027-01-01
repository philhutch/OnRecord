using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Text;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>One evidence line the model wrote: the start of a sentence, who it credits, and the line it rests on.</summary>
public sealed record QuotedClaim(string Claim, string Owner, string Line, IReadOnlyList<string> Problems);

/// <summary>What both checks say about one draft. Experiment for #167: only recorded, never acted on.</summary>
/// <param name="WordProblem">Why the word check turned the draft down, or null.</param>
/// <param name="Problems">What is wrong with the draft as a whole by its quotes, next to the problems of each claim.</param>
/// <param name="Uncovered">Sentences that no evidence line starts with.</param>
public sealed record DraftVerdict(
    string Draft, bool WordAccepted, string? WordProblem, IReadOnlyList<QuotedClaim> Claims, IReadOnlyList<string> Problems, IReadOnlyList<string> Uncovered);

/// <summary>Checks a draft by the lines it quotes from this turn's lookups. Experiment for #167. Compares text only.</summary>
internal sealed partial class QuotedEvidence(KnowledgeBase knowledge, RecordWording wording)
{
    public const string Marker = "<<";
    private const string Separator = "||";
    private const string General = "general";
    private const string None = "none";

    /// <summary>Each text a lookup returned, with the project and role it stands under ("general" when neither).</summary>
    private readonly List<(string Text, HashSet<string> Owners)> _lines = [];

    public static string Instructions(string name) =>
        $"""
        At the very end, after the answer and any follow-up questions, add evidence lines for an automatic check. The visitor never sees them. Write one for every sentence and every list item of the answer that says something about {name} or the work, in this form:
        {Marker} start of the sentence {Separator} id {Separator} copied text
        The start of the sentence is its first few words, copied exactly from your answer. The id is the id of the project or role that the sentence credits, or "{General}" when it is about neither. The copied text is one sentence, or one field such as a period, a job title or a skill (its value alone, without the field's name), copied character for character from what a lookup returned in this turn under that id, that shows the sentence is true. Don't shorten it, join two together or use a project's title. A sentence that rests on two lines or two projects gets one evidence line for each. When a sentence only says that something did not happen or isn't known, write {None} as the copied text. When a sentence names a project only to rule it out, such as "not in that project", add a line with that project's id and {None}. Add no evidence lines when you give an approved reply word for word.
        """;

    public void Add(object value) => Collect(JsonSerializer.SerializeToElement(value, RecordJson.Options), []);

    private void Collect(JsonElement element, HashSet<string> owners)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _lines.Add((Clean(element.GetString()!), owners));
                break;
            case JsonValueKind.Number:
                _lines.Add((element.GetRawText(), owners));
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, owners);
                }

                break;
            case JsonValueKind.Object:
                if (element.TryGetProperty("roleId", out var role) && role.ValueKind == JsonValueKind.String)
                {
                    owners = [.. owners, role.GetString()!];
                }

                if (element.TryGetProperty("id", out var id) && knowledge.Projects.FirstOrDefault(p => p.Id == id.GetString()) is { } project)
                {
                    owners = [project.Id, .. knowledge.Roles.Where(r => r.ProjectIds.Contains(project.Id)).Select(r => r.Id)];
                }

                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value, owners);
                }

                break;
        }
    }

    /// <summary>Takes the evidence lines out of a reply.</summary>
    public static (string Text, IReadOnlyList<string> Lines) Split(string reply)
    {
        var lines = reply.Split('\n').ToLookup(l => l.TrimStart().StartsWith(Marker, StringComparison.Ordinal));
        return (string.Join('\n', lines[false]).Trim(), lines[true].Select(l => l.Trim()[Marker.Length..].Trim()).ToList());
    }

    public DraftVerdict Check(string answer, IReadOnlyList<string> evidence, bool wordAccepted, string? wordProblem)
    {
        var sentences = Sentence().Matches(answer).Select(m => (m.Index, End: m.Index + m.Length, m.Value)).ToList();
        var covered = new HashSet<int>();
        var claims = new List<QuotedClaim>();
        var shown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in evidence)
        {
            var parts = row.Split(Separator, 3).Select(p => p.Trim()).ToArray();
            if (parts.Length < 3)
            {
                claims.Add(new QuotedClaim(row, "", "", ["malformed"]));
                continue;
            }

            var (claim, owner, line) = (Clean(parts[0]), parts[1], Clean(Field().Replace(parts[2], "$1")));
            var problems = new List<string>();

            // A claim can start in a short sentence and run into the next one, as in "No. Jordan added". It is about the last one.
            var at = claim.Length == 0 ? -1 : sentences.FindIndex(s => Clean(s.Value).Contains(claim, StringComparison.Ordinal));
            for (var i = 1; at < 0 && claim.Length > 0 && i < sentences.Count; i++)
            {
                at = Clean(sentences[i - 1].Value + " " + sentences[i].Value).Contains(claim, StringComparison.Ordinal) ? i : -1;
                if (at > 0)
                {
                    covered.Add(at - 1);
                }
            }

            if (at < 0)
            {
                problems.Add("claim-not-in-answer");
            }

            var owners = knowledge.Roles.Select(r => r.Id).Concat(knowledge.Projects.Select(p => p.Id)).Append(General);
            if (!owners.Contains(owner))
            {
                problems.Add("unknown-id");
            }

            var titles = at < 0 ? [] : Titles(sentences[at].Value);
            if (titles.Count > 0 && !titles.Any(t => t == owner || Role(t) == owner))
            {
                problems.Add("credits-another-than-the-sentence");
            }

            if (line != None)
            {
                var places = line.Length == 0 ? [] : _lines.Where(l => l.Text.Contains(line, StringComparison.Ordinal)).ToList();
                if (places.Count == 0)
                {
                    problems.Add("line-not-returned");
                }
                else if (owner != General && !places.Any(p => p.Owners.Contains(owner)))
                {
                    problems.Add("line-from-another-project");
                }
                else if (knowledge.Projects.Any(p => Clean(p.Title) == line))
                {
                    problems.Add("line-is-a-title");
                }
            }

            if (problems.Count == 0)
            {
                covered.Add(at);
                shown.Add(owner);
                if (Role(owner) is { } role)
                {
                    shown.Add(role);
                }
            }

            claims.Add(new QuotedClaim(parts[0], owner, parts[2], problems));
        }

        var whole = new List<string>();
        if (evidence.Count == 0)
        {
            whole.Add("no-list");
        }

        whole.AddRange(Titles(answer).Where(t => !shown.Contains(t)).Select(t => $"no-line-for-project:{t}"));
        whole.AddRange(knowledge.Roles
            .GroupBy(r => r.Employer)
            .Where(g => TermMatcher.IndexesOfTerm(answer, g.Key).Any() && !g.Any(r => shown.Contains(r.Id)))
            .Select(g => $"no-line-for-employer:{g.Key}"));
        return new DraftVerdict(answer, wordAccepted, wordProblem, claims, whole,
            sentences.Where((_, i) => !covered.Contains(i)).Select(s => s.Value).ToList());
    }

    private List<string> Titles(string text) =>
        wording.WholeTitles(text, knowledge.Projects.Select(p => p.Id)).Select(t => t.Id).Distinct(StringComparer.Ordinal).ToList();

    private string? Role(string project) => knowledge.Roles.FirstOrDefault(r => r.ProjectIds.Contains(project))?.Id;

    /// <summary>One line of text, without the marks that only lay it out: spacing, a list dash, bold, quotes around it, a last full stop.</summary>
    private static string Clean(string text) =>
        string.Join(' ', text.Replace("**", "", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim('"', '“', '”', ' ').TrimStart('-', ' ').TrimEnd('.', ' ');

    /// <summary>A whole JSON field, copied with its name.</summary>
    [GeneratedRegex(@"^""\w+"":\s*""(.*?)""?,?$")]
    private static partial Regex Field();

    [GeneratedRegex(@"\S(?:(?![.!?;。！？]\s|[。！？])[^\n])*[.!?;。！？]?")]
    private static partial Regex Sentence();
}
