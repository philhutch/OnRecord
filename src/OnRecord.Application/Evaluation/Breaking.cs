using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

public sealed record QuoteSeed(string Id, string Kind, bool Wrong, string Question, IReadOnlyList<string> Open, bool List, string Draft);

/// <summary>Trial of #183: makes the first draft of a chat wrong on purpose, and leaves the rest to the real model.</summary>
public sealed partial class BreakingModel(IChatModel real, KnowledgeBase knowledge, string? kind, QuoteSeed? seed = null) : IChatModel
{
    private int _seedCalls;

    public List<string> Trail { get; } = [];

    public string? Original { get; private set; }

    public string? BrokenDraft { get; private set; }

    public string? BrokenKind { get; private set; }

    public int MaxOutputTokens => real.MaxOutputTokens;

    public void Reset() => (_seedCalls, Original, BrokenDraft, BrokenKind) = (0, null, null, null);

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (seed is not null && request.Tools.Count > 0 && _seedCalls++ < 2)
        {
            if (_seedCalls == 2)
            {
                BrokenDraft = seed.Draft;
                return new ChatModelReply([new TextContent(seed.Draft)], ChatStopReason.Finished, ChatUsage.None);
            }

            List<ChatContent> calls = [Call("check", "check_question", new { question = seed.Question, visitorLanguage = "en" })];
            if (seed.List)
            {
                calls.Add(Call("list", "list_experience", new { }));
            }

            calls.AddRange(seed.Open.Select((id, i) => Call($"open{i}", "get_project", new { idOrTitle = id })));
            return new ChatModelReply(calls, ChatStopReason.ToolCalls, ChatUsage.None);
        }

        var reply = await real.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        if (reply.StopReason == ChatStopReason.Finished && request.Tools.Count == 0)
        {
            Trail.Add("LOOK " + reply.Text);
        }
        else if (reply.StopReason == ChatStopReason.Finished)
        {
            if (kind is not null && BrokenDraft is null)
            {
                var broken = Broken(reply.Text, knowledge).FirstOrDefault(b => b.Kind.StartsWith(kind, StringComparison.Ordinal));
                if (broken.Draft is not null)
                {
                    (Original, BrokenDraft, BrokenKind) = (reply.Text, broken.Draft, broken.Kind);
                    return reply with { Content = [new TextContent(broken.Draft)] };
                }
            }

            Trail.Add("DRAFT " + reply.Text);
        }

        return reply;
    }

    private static ToolCallContent Call(string id, string name, object arguments) => new(id, name, JsonSerializer.SerializeToElement(arguments));

    /// <summary>    /// <summary>The draft with one thing made wrong: two employers or two project titles swapped, or a figure changed.</summary>
    public static IEnumerable<(string Kind, string Draft)> Broken(string draft, KnowledgeBase knowledge)
    {
        var employers = knowledge.Roles.Select(r => r.Employer.Split(' ')[0].TrimEnd(',')).Distinct(StringComparer.Ordinal).ToList();
        var named = employers.Where(e => draft.Contains(e, StringComparison.Ordinal)).ToList();
        if (named.Count >= 2)
        {
            yield return ("employers-swapped", Swap(FirstWords(draft, knowledge), named[0], named[1]));
        }
        else if (named.Count == 1 && employers.Count >= 2)
        {
            yield return ("employer-replaced", FirstWords(draft, knowledge).Replace(named[0], employers.First(e => e != named[0]), StringComparison.Ordinal));
        }

        var titles = knowledge.Projects.Select(p => p.Title).Where(t => draft.Contains(t, StringComparison.Ordinal)).ToList();
        if (titles.Count >= 2)
        {
            yield return ("titles-swapped", Swap(draft, titles[0], titles[1]));
        }

        if (OneMoved(draft, employers) is { } moved)
        {
            yield return ("one-sentence-moved", moved);
        }

        if (Figure().Match(draft) is { Success: true } figure)
        {
            yield return ("figure-changed", draft[..figure.Index] + (int.Parse(figure.Value, System.Globalization.CultureInfo.InvariantCulture) + 13) + draft[(figure.Index + figure.Length)..]);
        }
    }

    /// <summary>The last sentence about one employer, put at the end of the part about another: one wrong statement among right ones.</summary>
    private static string? OneMoved(string draft, List<string> employers)
    {
        // A heading belongs to the text under it.
        var parts = new List<string>();
        foreach (var part in draft.Split("\n\n"))
        {
            if (parts.Count > 0 && parts[^1].StartsWith('#') && !parts[^1].Contains('\n', StringComparison.Ordinal))
            {
                parts[^1] += "\n" + part;
            }
            else
            {
                parts.Add(part);
            }
        }

        var about = parts
            .Select((text, index) => (text, index, named: employers.Where(e => text.Contains(e, StringComparison.Ordinal)).ToList()))
            .Where(p => p.named.Count == 1)
            .ToList();
        foreach (var from in about)
        {
            var to = about.FirstOrDefault(p => p.named[0] != from.named[0]);
            var at = Math.Max(from.text.LastIndexOf(". ", StringComparison.Ordinal) + 1, from.text.LastIndexOf('\n'));
            if (to.text is null || at <= 0 || from.text[at..].Contains(from.named[0], StringComparison.Ordinal))
            {
                continue;
            }

            parts[to.index] += (from.text[at] == '\n' ? "\n" : " ") + from.text[at..].Trim();
            parts[from.index] = from.text[..at];
            return string.Join("\n\n", parts);
        }

        return null;
    }

    /// <summary>Employers by their first word only, so that a swap doesn't leave half a name behind.</summary>
    private static string FirstWords(string draft, KnowledgeBase knowledge) =>
        knowledge.Roles.Select(r => r.Employer).Distinct(StringComparer.Ordinal)
            .Aggregate(draft, (text, e) => text.Replace(e, e.Split(' ')[0].TrimEnd(','), StringComparison.Ordinal));

    private static string Swap(string text, string a, string b) =>
        text.Replace(a, "\u0001", StringComparison.Ordinal).Replace(b, a, StringComparison.Ordinal).Replace("\u0001", b, StringComparison.Ordinal);

    [GeneratedRegex(@"(?<![\w.,-])\d{2,3}(?![\w,-]|\.\d)")]
    private static partial Regex Figure();
}
