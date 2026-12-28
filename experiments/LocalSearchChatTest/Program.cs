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

// Usage: LocalSearchChatTest <repository root> <search model folder> <projects: 18 or 100> <pass> <token budget>
// With DRY_RUN set, prints the hints and calls no model.
var root = Path.GetFullPath(args[0]);
var size = int.Parse(args[2]);
var pass = int.Parse(args[3]);
var budget = long.Parse(args[4]);

var questions = File.ReadLines(Path.Combine(root, "experiments/LocalSearchChatTest/questions.psv")).Skip(1)
    .Select(line => Regex.Split(line, @"(?<!\\)\|"))
    .Select(p => new Question(p[0], p[1], p[2].Split(';', StringSplitOptions.RemoveEmptyEntries),
        p[3].Replace("\\|", "|").Split(";;", StringSplitOptions.RemoveEmptyEntries), p[4]))
    .ToArray();
foreach (var fact in questions.SelectMany(q => q.Facts))
{
    _ = new Regex(fact); // A broken pattern must stop the run before it spends anything.
}

using var embedder = new MiniLmEmbedder(args[1]);
var portfolio = ScaledPortfolio.Build(size).Knowledge;
var queries = new RecordQueries(portfolio);
var search = new RecordSearch(queries, portfolio, embedder, ex => throw new InvalidOperationException("The search failed.", ex));

if (Environment.GetEnvironmentVariable("DRY_RUN") is not null)
{
    foreach (var q in questions)
    {
        Console.WriteLine($"{q.Id} [{string.Join(';', q.Projects)}] {string.Join(", ", search.Find(q.Text.Split(" >> ")[^1]).Select(h => h.Id))}");
    }

    return 0;
}

var guard = new RunTokenBudget(budget);
var model = EvalCommand.AnthropicModel(new LiveModelSettings("claude-haiku-5-5", null, new AnthropicChatModelOptions().MaxOutputTokens));
var rows = new ConcurrentBag<Row>();
var chats = questions.SelectMany(q => new[] { (q, On: true) });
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
    for (var attempt = 1; ; attempt++)
    {
        var meter = new Meter(model);
        var chat = new AnswerVisitorQuestion(meter, new RecordToolbox(queries, portfolio), guard,
            new InMemoryConversationLog(TimeSpan.FromHours(1)), portfolio, new ChatOptions(), search: on ? search : null);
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
            return new Row(size, pass, q.Id, q.Kind, on ? "on" : "off", hints, q.Facts.All(f => Regex.IsMatch(answer.Answer, f, RegexOptions.IgnoreCase)),
                q.Projects.All(links.Contains), links, [.. meter.Tools], meter.Calls, meter.Usage.InputTokens, meter.Usage.OutputTokens,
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

internal sealed record Row(int Size, int Pass, string Id, string Kind, string Method, string[] Hints, bool Facts, bool Linked, string[] Links,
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
