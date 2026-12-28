using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;
using OnRecord.Evals;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.LocalAi;

// Usage: CombinedSearchChatTest <repository root> <projects: 18 or 100> <passes, such as 1,2> <token budget> [only these ids, comma separated]
// With DRY_RUN set, prints the leads each method gives and calls no model.
var root = Path.GetFullPath(args[0]);
var size = int.Parse(args[1]);
var passes = args[2].Split(',').Select(int.Parse).ToArray();
var budget = long.Parse(args[3]);
var only = args.Length > 4 ? args[4].Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet() : [];
var lab = Path.Combine(root, "experiments/LocalAiRetrieval");

var questions = File.ReadLines(Path.Combine(root, "experiments/CombinedSearchChatTest/questions.psv")).Skip(1)
    .Select(line => Regex.Split(line, @"(?<!\\)\|"))
    .Select(p => new Question(p[0], p[1], p[2].Split(';', StringSplitOptions.RemoveEmptyEntries),
        p[3].Replace("\\|", "|").Split(";;", StringSplitOptions.RemoveEmptyEntries), p[4]))
    .Where(q => only.Count == 0 || only.Contains(q.Id))
    .ToArray();
foreach (var fact in questions.SelectMany(q => q.Facts))
{
    _ = new Regex(fact); // A broken pattern must stop the run before it spends anything.
}

using var encoder = new OnnxBiEncoder(new("MiniLM INT8", Path.Combine(lab, "artifacts/mini-int8.onnx"),
    Path.Combine(lab, "artifacts/mini-int8.vocab.txt"), PoolingMode.Mean, 128));

// Every method gets the same passages and the same fitting rule, on the made-up sample record's dev rows.
var sample = await new FileKnowledgeStore(Path.Combine(root, "examples/jordan-sample")).LoadAsync();
var sampleQueries = new RecordQueries(sample);
var dev = File.ReadLines(Path.Combine(lab, "cases.psv")).Skip(1).Select(CaseRow.Parse).Where(c => c.Split == "dev").ToArray();
var portfolio = ScaledPortfolio.Build(size).Knowledge;

string[] methods = ["none", "words", "minilm", "combined"];
var routers = new Dictionary<string, DetailChatRouter?> { ["none"] = null };
foreach (var method in methods.Skip(1))
{
    var fitted = Retriever(method, sample);
    var filter = Calibrator.Fit(dev.Select(c => new CaseTrial(c, new RecordSearchCoordinator(sampleQueries, fitted).Find(c.Text))), allowMarginPruning: true);
    Console.WriteLine($"{method}: cutoff {filter.Show:F2}, margin {filter.MarginRatio:F2}");
    routers[method] = new DetailChatRouter(portfolio, Retriever(method, portfolio), filter);
}

if (Environment.GetEnvironmentVariable("DRY_RUN") is not null)
{
    foreach (var q in questions)
    {
        Console.WriteLine($"{q.Id} [{string.Join(';', q.Projects)}] " + string.Join(" | ", methods.Skip(1)
            .Select(m => $"{m}: {string.Join(", ", routers[m]!.GetLeads(q.Text).Select(l => l.Id))}")));
    }

    return 0;
}

var guard = new RunTokenBudget(budget);
var model = EvalCommand.AnthropicModel(new LiveModelSettings("claude-haiku-5-5", null, new AnthropicChatModelOptions().MaxOutputTokens));
var rows = new ConcurrentBag<Row>();
foreach (var thisPass in passes)
{
    await Parallel.ForEachAsync(questions.Index(), new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (item, _) =>
    {
        // Rotate which method goes first, and reverse the order on the second pass.
        var order = Enumerable.Range(0, methods.Length).Select(i => methods[(i + item.Index) % methods.Length]);
        foreach (var method in thisPass % 2 == 0 ? order.Reverse() : order)
        {
            var row = await AskAsync(item.Item, method, thisPass);
            rows.Add(row);
            Console.WriteLine("ROW " + JsonSerializer.Serialize(row));
        }
    });
}

var failed = rows.Count(r => r.Outcome != nameof(ChatOutcome.Answered));
Console.WriteLine($"{rows.Count} chats, {failed} without an answer, {guard.Spent:N0} tokens");
return failed == 0 ? 0 : 1;

IRecordRetriever Retriever(string method, KnowledgeBase knowledge)
{
    var passages = PassageBuilder.BuildPlainPassages(knowledge, encoder.CountTokens, maxTokens: 120);
    var words = new Bm25Index(passages, knowledge.Profile.Name);
    return method switch
    {
        "words" => words,
        "minilm" => new DensePassageIndex(passages, encoder),
        _ => new ScoreHybridRetriever(passages, words, new DensePassageIndex(passages, encoder), "combined"),
    };
}

async Task<Row> AskAsync(Question q, string method, int pass)
{
    var router = routers[method];
    var leads = router?.GetLeads(q.Text).Select(l => l.Id).ToArray() ?? [];
    for (var attempt = 1; ; attempt++)
    {
        var meter = new Meter(model);
        var chat = new AnswerVisitorQuestion(meter, new RecordToolbox(new RecordQueries(portfolio), portfolio), guard,
            new InMemoryConversationLog(TimeSpan.FromHours(1)), portfolio, new ChatOptions { ExtraInstructions = router?.BuildLeadBlock(q.Text) });
        var watch = Stopwatch.StartNew();
        try
        {
            var answer = await chat.AskAsync(new VisitorQuestion(q.Text, null, "chat-test"));
            var links = answer.Sources.Select(s => s.Id).ToArray();
            var facts = q.Facts.Count(f => Regex.IsMatch(answer.Answer, f, RegexOptions.IgnoreCase));
            return new Row(size, pass, q.Id, q.Kind, method, leads, facts == q.Facts.Length, q.Projects.All(links.Contains), links,
                [.. meter.Tools], meter.Calls, meter.Usage.InputTokens, meter.Usage.OutputTokens, watch.Elapsed.TotalSeconds,
                answer.Outcome.ToString(), answer.Answer);
        }
        catch (Exception ex) when (attempt < 4)
        {
            Console.Error.WriteLine($"{q.Id} {method}: {ex.GetType().Name}, trying again");
            await Task.Delay(TimeSpan.FromSeconds(10 * attempt));
        }
    }
}

internal sealed record Question(string Id, string Kind, string[] Projects, string[] Facts, string Text);

internal sealed record Row(int Size, int Pass, string Id, string Kind, string Method, string[] Leads, bool Facts, bool Linked, string[] Links,
    string[] Tools, int Calls, long Input, long Output, double Seconds, string Outcome, string Answer);

internal sealed class Meter(IChatModel inner) : IChatModel
{
    public List<string> Tools { get; } = [];

    public int Calls { get; private set; }

    public ChatUsage Usage { get; private set; } = ChatUsage.None;

    public int MaxOutputTokens => inner.MaxOutputTokens;

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        var reply = await inner.CompleteAsync(request, cancellationToken);
        Calls++;
        Usage += reply.Usage;
        Tools.AddRange(reply.ToolCalls.Select(c => c.Name));
        return reply;
    }
}
