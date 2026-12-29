using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Evals;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.LocalSearch;
using OnRecord.LocalAi;

// Usage: LocalSearchChatTest <repository root> <search model folder> <projects: 18 or 100> <pass> <token budget> [arm: off, now, skill, wide or full] [question file] [ids or kinds, comma separated]
// With DRY_RUN set, prints the hints and calls no model.
var root = Path.GetFullPath(args[0]);
var size = int.Parse(args[2]);
var pass = int.Parse(args[3]);
var budget = long.Parse(args[4]);

var arm = args.ElementAtOrDefault(5) ?? "now";
var file = args.ElementAtOrDefault(6) ?? "questions.psv";
var only = args.ElementAtOrDefault(7)?.Split(',') ?? [];
Environment.SetEnvironmentVariable("HINT_VARIANT", arm); // Read once by the note, before the first question.

var questions = File.ReadLines(Path.Combine(root, "experiments/LocalSearchChatTest", file)).Skip(1)
    .Select(line => Regex.Split(line, @"(?<!\\)\|"))
    .Select(p => new Question(p[0], p[1], p[2].Split(';', StringSplitOptions.RemoveEmptyEntries),
        p[3].Replace("\\|", "|").Split(";;", StringSplitOptions.RemoveEmptyEntries), p[4]))
    .Where(q => only.Length == 0 || only.Contains(q.Id) || only.Contains(q.Kind))
    .ToArray();
foreach (var fact in questions.SelectMany(q => q.Facts))
{
    _ = new Regex(fact); // A broken pattern must stop the run before it spends anything.
}

using var embedder = new MiniLmEmbedder(args[1]);
var plain = Setup(false);
var named = Setup(true); // For questions that name a skill: the projects' text names the technology too.
(OnRecord.Domain.Knowledge.KnowledgeBase Portfolio, RecordQueries Queries, RecordSearch Search) Setup(bool namePlatforms)
{
    var knowledge = ScaledPortfolio.Build(size, namePlatforms).Knowledge;
    return (knowledge, new RecordQueries(knowledge), new RecordSearch(knowledge, embedder, ex => throw new InvalidOperationException("The search failed.", ex)));
}

(OnRecord.Domain.Knowledge.KnowledgeBase Portfolio, RecordQueries Queries, RecordSearch Search) For(Question q) => q.Kind is "broad" or "named" ? named : plain;

if (Environment.GetEnvironmentVariable("DRY_RUN") is not null)
{
    foreach (var q in questions)
    {
        Console.WriteLine($"{q.Id} [{string.Join(';', q.Projects)}] {string.Join(", ", For(q).Search.Find(q.Text.Split(" >> ")[^1]).Select(h => h.Id))}");
    }

    return 0;
}

var guard = new RunTokenBudget(budget);
var model = EvalCommand.AnthropicModel(new LiveModelSettings("claude-haiku-5-5", null, arm is "off" or "now" ? 2048 : new AnthropicChatModelOptions().MaxOutputTokens));
var rows = new ConcurrentBag<Row>();
var chats = questions.SelectMany(q => new[] { (q, On: arm != "off") });
await Parallel.ForEachAsync(chats, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (chat, _) =>
{
    var row = await AskAsync(chat.q, chat.On);
    rows.Add(row);
    Console.WriteLine("ROW " + JsonSerializer.Serialize(row));
});

var failed = rows.Count(r => r.Outcome != nameof(ChatOutcome.Answered));
Console.WriteLine($"{rows.Count} chats, {failed} without an answer, {guard.Spent:N0} tokens");
return failed == 0 ? 0 : 1;

async Task<Row> AskAsync(Question q, bool on)
{
    var (portfolio, queries, search) = For(q);
    for (var attempt = 1; ; attempt++)
    {
        var meter = new Meter(model);
        var chat = new AnswerVisitorQuestion(meter, new RecordToolbox(queries, portfolio), guard,
            new InMemoryConversationLog(TimeSpan.FromHours(1)), portfolio, new ChatOptions { MaxSources = q.Kind is "broad" or "related" ? 50 : 4, MaxToolRounds = arm is "off" or "now" ? 6 : new ChatOptions().MaxToolRounds }, search: on ? search : null);
        var watch = Stopwatch.StartNew();
        try
        {
            ChatAnswer? answer = null;
            foreach (var text in q.Text.Split(" >> "))
            {
                answer = await chat.AskAsync(new VisitorQuestion(text, answer?.ConversationId, "chat-test"));
            }

            var links = answer!.Sources.Select(s => s.Id).ToArray();
            var hints = on ? search.Find(q.Text.Split(" >> ")[^1]).Select(h => h.Id).ToArray() : [];
            var wanted = q.Projects.SelectMany(p => p.Replace("any:", "").Split("skill:") is [_, var skill]
                ? portfolio.Projects.Where(x => x.Skills.Contains(skill)).Select(x => x.Id) : [p.Replace("any:", "")]).ToArray();
            var covered = wanted.Intersect(links).Count();
            var coveredByFour = wanted.Intersect(links.Take(4)).Count();
            var linked = q.Kind is "broad" or "related" ? covered > 0 : covered == wanted.Length;
            return new Row(size, pass, q.Id, q.Kind, arm, hints, q.Facts.All(f => Regex.IsMatch(answer.Answer, f, RegexOptions.IgnoreCase)),
                linked, covered, coveredByFour, wanted.Length, links, [.. meter.Tools], meter.Calls, meter.Usage.InputTokens, meter.Usage.OutputTokens,
                meter.Usage.CacheReadTokens, watch.Elapsed.TotalSeconds, answer.Outcome.ToString(), answer.Answer, [.. meter.Checks]);
        }
        catch (Exception ex) when (attempt < 4)
        {
            Console.Error.WriteLine($"{q.Id}: {ex.GetType().Name}, trying again");
            await Task.Delay(TimeSpan.FromSeconds(10 * attempt));
        }
    }
}

internal sealed record Question(string Id, string Kind, string[] Projects, string[] Facts, string Text);

internal sealed record Row(int Size, int Pass, string Id, string Kind, string Method, string[] Hints, bool Facts, bool Linked, int Covered, int CoveredByFour, int Wanted, string[] Links,
    string[] Tools, int Calls, long Input, long Output, long CacheRead, double Seconds, string Outcome, string Answer, string[] Checks);

internal sealed class Meter(IChatModel inner) : IChatModel
{
    public List<string> Tools { get; } = [];

    /// <summary>What the engine sent back about a draft, and the draft.</summary>
    public List<string> Checks { get; } = [];

    public int Calls { get; private set; }

    public ChatUsage Usage { get; private set; } = ChatUsage.None;

    public int MaxOutputTokens => inner.MaxOutputTokens;

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Messages[^1].Content is [TextContent { Text: var note }] && note.StartsWith("This is an automatic check", StringComparison.Ordinal))
        {
            Checks.Add(note + " DRAFT: " + string.Concat(request.Messages[^2].Content.OfType<TextContent>().Select(t => t.Text)));
        }

        var reply = await inner.CompleteAsync(request, cancellationToken);
        Calls++;
        Usage += reply.Usage;
        Tools.AddRange(reply.ToolCalls.Select(c => c.Name));
        return reply;
    }
}
