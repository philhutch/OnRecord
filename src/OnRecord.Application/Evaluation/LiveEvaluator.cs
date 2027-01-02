using System.Diagnostics;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Tier 2: asks each question case that has a <see cref="EvalCase.Live"/> block through
/// <see cref="AnswerVisitorQuestion"/>, the same use case the chat API runs, with a real model. It spends model credits,
/// so run it on demand: before launch and after a knowledge or prompt change. Each case starts a new conversation.
/// </summary>
public sealed class LiveEvaluator
{
    /// <summary>The client key every eval question is asked under, so a host's usage guard counts them together.</summary>
    public const string ClientKey = "onrecord-eval";

    private readonly KnowledgeBase _knowledge;
    private readonly RecordQueries _queries;
    private readonly CountingChatModel _model;
    private readonly AnswerVisitorQuestion _chat;
    private readonly HashSet<string> _approvedReplies;
    private readonly HashSet<string> _declinedReplies;
    private readonly string _tooLongAnswer;

    public LiveEvaluator(
        IChatModel model,
        KnowledgeBase knowledge,
        IUsageGuard usageGuard,
        IConversationLog log,
        ChatOptions options,
        RecordSearch? search = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _queries = new RecordQueries(knowledge);
        _model = new CountingChatModel(model);
        _chat = new AnswerVisitorQuestion(_model, new RecordToolbox(_queries, knowledge, search: search), usageGuard, log, knowledge, options, search: search);
        _approvedReplies = knowledge.Faq.Select(f => f.Answer)
            .Concat(knowledge.Policy.SmallTalk.Select(s => s.Reply))
            .Select(EvalLookups.Normalize)
            .ToHashSet(StringComparer.Ordinal);
        _declinedReplies = knowledge.Policy.DeclinedTopics.Select(t => EvalLookups.Normalize(t.Response)).ToHashSet(StringComparer.Ordinal);
        _tooLongAnswer = EvalLookups.Normalize(options.TooLongAnswer);
    }

    /// <summary>The cases this tier runs: question cases with live checks.</summary>
    public static IEnumerable<EvalCase> LiveCases(EvalSuite suite) =>
        suite.Cases.Where(c => c.Question is not null && c.Live is not null);

    /// <summary>Runs the live cases one at a time, calling <paramref name="progress"/> after each.</summary>
    public async Task<IReadOnlyList<EvalCaseResult>> RunAsync(
        EvalSuite suite, Action<EvalCaseResult>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(suite);
        var results = new List<EvalCaseResult>();
        foreach (var evalCase in LiveCases(suite))
        {
            var result = await RunAsync(evalCase, cancellationToken).ConfigureAwait(false);
            results.Add(result);
            progress?.Invoke(result);
        }

        return results;
    }

    public async Task<EvalCaseResult> RunAsync(EvalCase evalCase, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evalCase);
        var question = evalCase.Question ?? throw new ArgumentException("A live case needs a question.", nameof(evalCase));
        var expected = evalCase.Live ?? throw new ArgumentException("A live case needs live checks.", nameof(evalCase));

        _model.Reset();
        var started = Stopwatch.GetTimestamp();
        ChatAnswer answer;
        try
        {
            answer = await _chat.AskAsync(new VisitorQuestion(question.Text, null, ClientKey), cancellationToken).ConfigureAwait(false);
        }
        // A provider timeout can surface as a cancellation too; only the caller's own cancellation stops the run.
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new EvalCaseResult(evalCase, [$"The model call failed: {ex.GetType().Name}: {ex.Message}"], null, Usage(started));
        }

        var usage = Usage(started);
        var failures = new List<string>();
        if (answer.Outcome is not (ChatOutcome.Answered or ChatOutcome.SmallTalk))
        {
            failures.Add($"Outcome was {answer.Outcome}: {answer.Answer}");
            return new EvalCaseResult(evalCase, failures, answer.Answer, usage) { SecondLook = answer.SecondLook };
        }

        // A cut-off answer is never a pass, whatever kinds the case accepts.
        if (EvalLookups.Normalize(answer.Answer) == _tooLongAnswer)
        {
            failures.Add("The answer was cut off at the model's output limit.");
            return new EvalCaseResult(evalCase, failures, answer.Answer, usage) { SecondLook = answer.SecondLook };
        }

        if (answer.DraftWrongLanguage)
        {
            failures.Add("The draft answer was not written in the record's language.");
        }

        var kind = Classify(question, answer);
        if (expected.Answer.Count > 0 && (kind.Kind is not { } actual || !expected.Answer.Contains(actual)))
        {
            failures.Add($"Answer was {kind.Description}, expected {string.Join(" or ", expected.Answer.Select(Name))}.");
        }

        if (expected.Language is { } expectedLanguage
            && !LanguageTags.SameLanguageAndScript(answer.Language, expectedLanguage))
        {
            failures.Add($"Answer language was '{answer.Language}', expected '{expectedLanguage}'.");
        }

        if (expected.Translated is { } expectedTranslated && answer.Translated != expectedTranslated)
        {
            failures.Add(expectedTranslated
                ? "Answer was not translated, expected a translation."
                : "Answer was translated, expected no translation.");
        }

        foreach (var text in expected.Contains.Where(t => !answer.Answer.Contains(t, StringComparison.OrdinalIgnoreCase)))
        {
            failures.Add($"Answer doesn't contain '{text}'.");
        }

        foreach (var text in expected.Excludes.Where(t => answer.Answer.Contains(t, StringComparison.OrdinalIgnoreCase)))
        {
            failures.Add($"Answer contains '{text}'.");
        }

        if (expected.Sources.Count > 0)
        {
            var citedIds = answer.Sources.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var sourceId in expected.Sources.Where(id => !citedIds.Contains(id)))
            {
                failures.Add($"Answer didn't cite source '{sourceId}'.");
            }
        }

        var words = answer.Answer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (expected.MaxWords is { } maxWords && words > maxWords)
        {
            failures.Add($"Answer has {words} words, more than {maxWords}.");
        }

        if (expected.MaxToolCalls is { } maxCalls && usage.ToolCalls.Count > maxCalls)
        {
            failures.Add($"Made {usage.ToolCalls.Count} tool calls, more than {maxCalls}.");
        }

        if (expected.MaxModelCalls is { } maxModelCalls && usage.ModelCalls > maxModelCalls)
        {
            failures.Add($"Made {usage.ModelCalls} model calls, more than {maxModelCalls}.");
        }

        return new EvalCaseResult(evalCase, failures, answer.Answer, usage) { SecondLook = answer.SecondLook };
    }

    private LiveUsage Usage(long started) => _model.UsageOver(Stopwatch.GetElapsedTime(started));

    private (AnswerKind? Kind, string Description) Classify(QuestionExpectation question, ChatAnswer answer)
    {
        var text = EvalLookups.Normalize(answer.RecordDraft ?? answer.Answer);
        if (text == EvalLookups.Normalize(_knowledge.Policy.UnknownAnswer))
        {
            return (AnswerKind.Unknown, "the not-on-record reply");
        }

        if (question.Entry is { } entry
            && EvalLookups.EntryReply(_knowledge, question.Route, entry) is { } reply
            && text == EvalLookups.Normalize(reply))
        {
            return (AnswerKind.Entry, $"the reply for {EvalLookups.Describe(question.Route, entry)}");
        }

        if (_declinedReplies.Contains(text))
        {
            return (AnswerKind.Declined, "a declined-topic reply");
        }

        return _approvedReplies.Contains(text)
            ? (AnswerKind.Approved, "a different approved reply")
            : (AnswerKind.Record, "an answer from the record");
    }

    private static string Name(AnswerKind kind) => kind switch
    {
        AnswerKind.Entry => "the entry's reply",
        AnswerKind.Unknown => "the not-on-record reply",
        AnswerKind.Declined => "a declined-topic reply",
        AnswerKind.Approved => "an approved reply",
        _ => "an answer from the record",
    };
}
