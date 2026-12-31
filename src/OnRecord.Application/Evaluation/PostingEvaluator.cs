using System.Collections.Concurrent;
using System.Diagnostics;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Tier 2 for job postings: matches each one with <see cref="MatchJobPosting"/>, the same use case the chat API runs, with a real model
/// that points to related work. Like <see cref="LiveEvaluator"/>, it spends model credits.
/// </summary>
public sealed class PostingEvaluator
{
    /// <summary>
    /// How often each posting runs. One of the runs has the lines from the last to the first: if the model swaps the evidence of two lines,
    /// both sentences are real and only the cases can notice.
    /// </summary>
    public const int Runs = 3;

    private readonly IChatModel _model;
    private readonly PostingScore _score;
    private readonly RecordQueries _queries;
    private readonly Func<IChatModel, Action<Exception>, MatchJobPosting> _matchWith;

    public PostingEvaluator(
        IChatModel model,
        KnowledgeBase knowledge,
        IUsageGuard usageGuard,
        IConversationLog log,
        ChatOptions chatOptions,
        JobMatchOptions options,
        RecordSearch? search = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(options);
        _model = model;
        _score = new PostingScore(knowledge);
        _queries = new RecordQueries(knowledge);
        _matchWith = (counted, onFailure) => new MatchJobPosting(
            _queries, usageGuard, log, chatOptions, options, search: search, related: new RelatedWork(knowledge, _queries, counted, usageGuard, options.RelatedWork, onFailure: onFailure));
    }

    /// <summary>Runs the postings one at a time, calling <paramref name="progress"/> after each.</summary>
    /// <param name="tuning">One run, and without the postings that are held back.</param>
    public async Task<IReadOnlyList<EvalPostingResult>> RunAsync(
        EvalSuite suite, bool tuning = false, Action<EvalPostingResult>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(suite);
        var results = new List<EvalPostingResult>();
        for (var run = 1; run <= (tuning ? 1 : Runs); run++)
        {
            foreach (var posting in suite.Postings.Where(p => !tuning || !p.HeldBack))
            {
                var result = await RunAsync(posting, run, backwards: run == 2, cancellationToken).ConfigureAwait(false);
                results.Add(result);
                progress?.Invoke(result);
            }
        }

        return results;
    }

    public async Task<EvalPostingResult> RunAsync(EvalPosting posting, int run, bool backwards, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(posting);
        IReadOnlyList<EvalPostingLine> lines = backwards ? [.. posting.Lines.Reverse()] : posting.Lines;

        // Of this run alone, because a call that is given up on can still end during the next one.
        var model = new CountingChatModel(_model);
        var errors = new ConcurrentQueue<string>();
        var match = _matchWith(model, ex => errors.Enqueue($"{ex.GetType().Name}: {ex.Message}"));
        var started = Stopwatch.GetTimestamp();
        IReadOnlyList<MatchedRequirement> matched = [];
        try
        {
            var result = await match.MatchAsync(new JobPosting(TextOf(lines), null, LiveEvaluator.ClientKey), cancellationToken).ConfigureAwait(false);
            matched = result.Requirements;
            if (result.Outcome != JobMatchOutcome.Matched)
            {
                errors.Enqueue($"Outcome was {result.Outcome}: {result.Answer}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            errors.Enqueue($"{ex.GetType().Name}: {ex.Message}");
        }

        var usage = model.UsageOver(Stopwatch.GetElapsedTime(started));
        return new EvalPostingResult(
            posting, run, backwards, [.. lines.Select((line, i) => Check(line, matched.ElementAtOrDefault(i)))], [.. errors], usage);
    }

    private EvalLineResult Check(EvalPostingLine line, MatchedRequirement? matched)
    {
        if (matched is null)
        {
            return _score.Check(line, null);
        }

        var demoted = _queries.MatchLine(line.Text).Places.Select(p => p.Skill).ToHashSet(StringComparer.Ordinal);
        demoted.ExceptWith(matched.Places.Select(p => p.Skill));
        return _score.Check(line, matched.Related, demoted);
    }

    /// <summary>The posting's text. <see cref="EvalSuiteValidator"/> checks that each line of it is read as one requirement.</summary>
    internal static string TextOf(IEnumerable<EvalPostingLine> lines) =>
        "Requirements:\n" + string.Join('\n', lines.Select(l => $"- {l.Text}"));
}
