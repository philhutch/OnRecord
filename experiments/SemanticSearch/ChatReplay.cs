using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Evaluation;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.SemanticSearch;

namespace SemanticSearch;

// Evaluation only. Supply search leads through the existing extra-instructions hook,
// before reservation, so the added text counts against the same token budget.
internal sealed class ChatReplay(KnowledgeBase knowledge, ISemanticSearch? search, float cutoff)
{
    private readonly RecordQueries _queries = new(knowledge);
    private readonly Dictionary<(SemanticSourceKind, string), Source> _sources = Source.Read(knowledge)
        .DistinctBy(s => (s.Kind, s.Id)).ToDictionary(s => (s.Kind, s.Id));

    public string? Hints(string question)
    {
        if (search is null || _queries.MatchSmallTalk(question) is not null ||
            _queries.CheckQuestion(question).Candidates.Count > 0)
        {
            return null;
        }

        Retrieval result;
        try
        {
            result = new Retriever(_queries, search).Find(question);
        }
        catch (Exception error) when (error is OnnxRuntimeException or IOException or InvalidDataException or TimeoutException)
        {
            Console.Error.WriteLine($"Using baseline after retrieval failure: {error.GetType().Name}");
            return null;
        }
        var suggestions = result.Candidates.Where(hit => hit.Score >= cutoff)
            .Select(hit => (hit.Kind, hit.Id)).Where(_sources.ContainsKey).Distinct().Take(3).ToArray();
        if (suggestions.Length == 0)
        {
            return null;
        }

        var direct = result.Direct.Skills.Select(s => (SemanticSourceKind.Skill, s.Name));
        var excerpts = direct.Concat(suggestions).Distinct().Take(5)
            .Select(key => _sources[key]).Select(s => new { source = s.Kind.ToString(), s.Id, s.Excerpt });
        return """
            Possible lookup targets from the published record. These are leads only. Follow the usual
            check_question and evidence rules. Verify relevance with tools before using any detail.
            A similar skill does not establish experience with the requested skill.
            """ + "\n" + JsonSerializer.Serialize(excerpts);
    }

    public async Task<(EvalCaseResult Result, bool Hinted)> AskAsync(EvalCase item, IChatModel provider, RunTokenBudget guard, bool enabled)
    {
        var hints = enabled ? Hints(item.Question!.Text) : null;
        var evaluator = new LiveEvaluator(provider, knowledge, guard, new InMemoryConversationLog(TimeSpan.FromHours(1)),
            new ChatOptions { ExtraInstructions = hints });
        return (await evaluator.RunAsync(item), hints is not null);
    }

    public async Task CompareAsync(IChatModel provider, string modelId, long budget, TextWriter output)
    {
        var suite = await EvalSuiteFile.LoadAsync("chat.yaml", knowledge);
        if (new RecordEvaluator(_queries).Run(suite).Any(result => !result.Passed))
        {
            throw new InvalidDataException("Question routing has changed. Review chat.yaml.");
        }
        var guard = new RunTokenBudget(budget);
        for (var repetition = 0; repetition < 2; repetition++)
        {
            foreach (var item in LiveEvaluator.LiveCases(suite))
            {
                // Reverse the order in the second repetition to reduce cache and warm-up bias.
                foreach (var enabled in new[] { repetition == 1, repetition == 0 })
                {
                    var meter = new Meter(provider);
                    var start = Stopwatch.GetTimestamp();
                    var (result, hinted) = await AskAsync(item, meter, guard, enabled);
                    var elapsed = Stopwatch.GetElapsedTime(start);
                    if (result.Answer is null || result.Answer == new ChatOptions().LimitReachedAnswer)
                    {
                        throw new InvalidOperationException($"Incomplete pair for {item.Name}. Check provider and token budget.");
                    }
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        modelId, repetition, item.Name, enabled, hinted, result.Passed, result.Answer, result.Failures,
                        elapsedMs = elapsed.TotalMilliseconds, result.Usage, meter.Tokens
                    }));
                    output.Flush();
                }
            }
        }
    }

    private sealed class Meter(IChatModel inner) : IChatModel
    {
        public ChatUsage Tokens { get; private set; } = ChatUsage.None;
        public int MaxOutputTokens => inner.MaxOutputTokens;

        public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            var reply = await inner.CompleteAsync(request, cancellationToken);
            Tokens += reply.Usage;
            return reply;
        }
    }
}
