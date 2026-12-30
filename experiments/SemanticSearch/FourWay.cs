using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using OnRecord.Application.Chat;
using OnRecord.Application.Evaluation;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.SemanticSearch;

namespace SemanticSearch;

// All inputs are local fictional fixtures. Only the question reaches the chat use case.
// Scoring is a separate pass with the arm names and usage removed.
internal static class FourWay
{
    internal static EvalCase[] Questions(string path)
    {
        var rows = File.ReadLines(path).Skip(1).Select((line, i) =>
        {
            var fields = line.Split('|');
            if (fields.Length != 3 || fields.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"Malformed trial row {i + 1}.");
            return new EvalCase($"Q{i + 1:00}", fields[0], new(fields[1], QuestionRoute.Record, null),
                Live: new([AnswerKind.Record, AnswerKind.Unknown], [], []));
        }).ToArray();
        if (rows.Length != 60 || rows.DistinctBy(r => r.Question!.Text).Count() != rows.Length ||
            rows.GroupBy(r => r.Group).Count(g => g.Count() == 10) != 6)
            throw new InvalidDataException("Expected six groups of ten distinct questions.");
        return rows;
    }

    internal static async Task RunAsync(string[] args)
    {
        var knowledge = await new FileKnowledgeStore("../../examples/jordan-sample").LoadAsync();
        var queries = new RecordQueries(knowledge);
        var questions = Questions("phase2.psv");
        var calibration = File.ReadLines("cases.psv").Where(l => l.StartsWith("dev|", StringComparison.Ordinal))
            .Select(Case.Parse).ToArray();
        if (questions.Any(q => calibration.Any(c => c.Text == q.Question!.Text)) ||
            new RecordEvaluator(queries).Run(new EvalSuite(questions)).Any(r => !r.Passed))
            throw new InvalidDataException("Review question routing or calibration overlap.");

        var sources = Source.Read(knowledge).ToArray();
        using var mini = new OnnxEncoder("mini");
        using var bge = new OnnxEncoder("bge");
        Dictionary<string, ISemanticSearch?> indexes = new()
        {
            ["baseline"] = null,
            ["words"] = SearchIndex.Lexical(sources),
            ["mini"] = SearchIndex.Semantic(sources, mini),
            ["bge"] = SearchIndex.Semantic(sources, bge)
        };
        using var preview = args.Length == 1 ? File.CreateText("artifacts/phase2-leads.jsonl") : null;
        Dictionary<string, ChatReplay> arms = [];
        foreach (var (name, index) in indexes)
        {
            var retriever = new Retriever(queries, index);
            var cuts = Thresholds.Fit(calibration.Select(c => new Trial(c, retriever.Find(c.Text))));
            var replay = new ChatReplay(knowledge, index, cuts.Show);
            arms.Add(name, replay);
            var hints = 0;
            foreach (var item in questions)
            {
                var text = item.Question!.Text;
                var direct = queries.MatchRequirements([text]).Requirements.Single();
                if (JsonSerializer.Serialize(direct) != JsonSerializer.Serialize(retriever.Find(text).Direct))
                    throw new InvalidDataException($"Direct match changed on {item.Name}.");
                var hint = replay.Hints(text);
                if (hint is not null) hints++;
                preview?.WriteLine(JsonSerializer.Serialize(new { arm = name, item.Name, hint }));
            }
            Console.WriteLine($"{name}: cutoff {cuts.Show}, hints for {hints}/{questions.Length}");
        }

        if (args.Length == 1) return;
        if (!long.TryParse(args[3], out var budget) || budget <= 0 ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
            throw new ArgumentException("Specify provider credentials and a positive token budget.");
        var provider = new AnthropicChatModel(new AnthropicClient(), new AnthropicChatModelOptions { Model = args[2] });
        using var output = File.CreateText("artifacts/phase2.jsonl");
        await CompareAsync(questions, arms, provider, args[2], budget, output);
    }

    internal static async Task CompareAsync(EvalCase[] questions, Dictionary<string, ChatReplay> arms,
        IChatModel provider, string modelId, long budget, TextWriter output)
    {
        var guard = new RunTokenBudget(budget);
        // Rotate the four arms across each block of four questions. Each wave has
        // one request per index, four different questions and independent conversations.
        foreach (var block in questions.Chunk(arms.Count))
        {
            for (var wave = 0; wave < arms.Count; wave++)
            {
                var calls = arms.Select(async (pair, i) =>
                {
                    var item = block[(wave + i) % block.Length];
                    var meter = new ChatReplay.Meter(provider);
                    var start = Stopwatch.GetTimestamp();
                    var hints = pair.Value.Hints(item.Question!.Text);
                    var searchMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var result = await pair.Value.EvaluateAsync(item, meter, guard, hints);
                    var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (result.Answer is null || result.Answer == new ChatOptions().LimitReachedAnswer)
                        throw new InvalidOperationException($"Incomplete run at {item.Name}. Check provider and budget.");
                    return JsonSerializer.Serialize(new
                    {
                        modelId, arm = pair.Key, item.Name, item.Group, hinted = hints is not null,
                        result.Answer, result.Failures, searchMs, elapsedMs, result.Usage, meter.Tokens
                    });
                });
                foreach (var line in await Task.WhenAll(calls))
                    output.WriteLine(line);
                output.Flush();
            }
            Console.WriteLine($"Completed through {block[^1].Name}, {guard.Spent} tokens used.");
        }
    }
}
