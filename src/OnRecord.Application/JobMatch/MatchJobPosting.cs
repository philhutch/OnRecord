using System.Diagnostics;
using System.Globalization;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;

namespace OnRecord.Application.JobMatch;

public enum JobMatchOutcome
{
    /// <summary>The posting has requirements. That says nothing about how many of them match.</summary>
    Matched,

    /// <summary>No requirement was recognised in the text.</summary>
    NoRequirements,

    /// <summary>The text was blank, too long, only a link, or had too many requirements.</summary>
    Rejected,

    /// <summary>A usage limit stopped the posting.</summary>
    LimitReached,

    /// <summary>Something failed. Hosts set this; the use case lets the error through.</summary>
    Unavailable,
}

/// <summary>A pasted job posting. <see cref="ConversationId"/> is null when it starts a chat.</summary>
public sealed record JobPosting(string Text, ConversationId? ConversationId, string ClientKey)
{
    /// <summary>Where the chat started, as in <see cref="VisitorQuestion.Source"/>.</summary>
    public string? Source { get; init; }
}

/// <summary>
/// One requirement line, in the posting's own words, with every place in it that names a skill on record and every project that shows
/// one of those skills, best first. A match says that a word is on record, never that the requirement is met.
/// </summary>
public sealed record MatchedRequirement(
    string Text,
    bool NiceToHave,
    IReadOnlyList<SkillPlace> Places,
    IReadOnlyList<ShowingProject> Projects)
{
    private const int ProjectsAtFirst = 3;

    /// <summary>
    /// How many of a line's projects the page has in view before the visitor asks for more: three, more when it takes more to show every
    /// skill, and all of them rather than "1 more". It is the rule of <c>projectsToShow</c> in chat.js.
    /// </summary>
    internal static int ProjectsInView(IReadOnlyList<ShowingProject> projects)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var needed = 0;
        for (var i = 0; i < projects.Count; i++)
        {
            var before = seen.Count;
            seen.UnionWith(projects[i].Skills);
            needed = seen.Count > before ? i + 1 : needed;
        }

        var shown = Math.Max(ProjectsAtFirst, needed);
        return projects.Count - shown > 1 ? shown : projects.Count;
    }

    /// <summary>
    /// Work that the chat model pointed to for the part of the line that didn't match. Empty when it found nothing, and null when it didn't
    /// get to the line.
    /// </summary>
    public IReadOnlyList<RelatedRow>? Related { get; init; }
}

/// <summary>
/// The requirements in the posting's order, and the lines that weren't taken for one. <see cref="Answer"/> is what to tell the visitor
/// when there is no result to show, and null when there is.
/// </summary>
public sealed record JobMatchResult(
    JobMatchOutcome Outcome,
    ConversationId? ConversationId,
    string? Answer,
    IReadOnlyList<MatchedRequirement> Requirements,
    IReadOnlyList<string> Skipped);

/// <summary>
/// Shows what is on record for each requirement of a pasted job posting: reads the requirement lines, finds the skills they name, puts the
/// projects closest to each line first, lets the chat model point to related work, and logs the turn. No model reads the whole posting, and
/// everything but the related work goes on without one. docs/job-match.md has the design.
/// </summary>
public sealed class MatchJobPosting
{
    private readonly RecordQueries _queries;
    private readonly IUsageGuard _usageGuard;
    private readonly IConversationLog _log;
    private readonly ChatOptions _chatOptions;
    private readonly JobMatchOptions _options;
    private readonly TimeProvider _time;
    private readonly OnRecordMetrics? _metrics;
    private readonly RecordSearch? _search;
    private readonly ConversationGates _gates;
    private readonly RelatedWork? _related;

    /// <param name="search">Orders the projects. Without it, or when it fails, the newest come first.</param>
    /// <param name="gates">The chat's own, so that a question and a posting in one conversation wait for each other.</param>
    /// <param name="related">Finds related work. Without it, the result has the matching words only.</param>
    public MatchJobPosting(
        RecordQueries queries,
        IUsageGuard usageGuard,
        IConversationLog log,
        ChatOptions chatOptions,
        JobMatchOptions options,
        TimeProvider? time = null,
        OnRecordMetrics? metrics = null,
        RecordSearch? search = null,
        ConversationGates? gates = null,
        RelatedWork? related = null)
    {
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _usageGuard = usageGuard ?? throw new ArgumentNullException(nameof(usageGuard));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _chatOptions = chatOptions ?? throw new ArgumentNullException(nameof(chatOptions));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        chatOptions.Validate();
        options.Validate();
        _time = time ?? TimeProvider.System;
        _metrics = metrics;
        _search = search;
        _gates = gates ?? new ConversationGates();
        _related = related;
    }

    public async Task<JobMatchResult> MatchAsync(JobPosting posting, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(posting);
        var started = Stopwatch.GetTimestamp();
        using var activity = OnRecordTelemetry.StartJobMatch();

        // The time runs from here, so that it covers all that the visitor waits for.
        using var limit = new CancellationTokenSource(_related is null ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(_options.RelatedWork.TimeLimitSeconds), _time);
        using var timeUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            var result = await MatchCheckedAsync(posting, activity, timeUp.Token, cancellationToken).ConfigureAwait(false);
            OnRecordTelemetry.RecordJobMatch(activity, _metrics, result, Stopwatch.GetElapsedTime(started));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            activity?.SetTag("error.type", ex.GetType().FullName);
            OnRecordTelemetry.RecordJobMatch(
                activity, _metrics, WithoutResult(JobMatchOutcome.Unavailable, null, ""), Stopwatch.GetElapsedTime(started));
            throw;
        }
        finally
        {
            // Nothing is left to wait for a call that still runs.
            await timeUp.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <param name="timeUp">Ends the related work, and nothing else.</param>
    private async Task<JobMatchResult> MatchCheckedAsync(JobPosting posting, Activity? activity, CancellationToken timeUp, CancellationToken cancellationToken)
    {
        // A rejected posting isn't logged and counts towards no limit, so the visitor can put it right and try again.
        JobMatchResult Rejected(string answer) => WithoutResult(JobMatchOutcome.Rejected, posting.ConversationId, answer);

        var text = posting.Text?.Trim() ?? "";
        if (text.Length == 0)
        {
            return Rejected("Please paste a job posting.");
        }

        if (text.Length > _options.MaxPostingLength)
        {
            return Rejected(string.Create(CultureInfo.InvariantCulture,
                $"That's over {_options.MaxPostingLength:N0} characters. Try pasting just the list of what they're looking for."));
        }

        if (IsOnlyALink(text))
        {
            return Rejected("Please paste the posting's text. I can't open links.");
        }

        var read = PostingReader.Read(text, line => _queries.SkillsNamedIn(line).Count > 0);
        if (read.Requirements.Count > _options.MaxRequirements)
        {
            return Rejected($"That's more than {_options.MaxRequirements} requirements. Try pasting the ones that matter most.");
        }

        using var gate = await _gates.EnterAsync(posting.ConversationId, cancellationToken).ConfigureAwait(false);

        // From here on it goes as for a question: an unknown or expired id starts a fresh conversation, and only a conversation that
        // starts here records where it came from.
        var conversation = posting.ConversationId is { } existing
            ? await _log.GetAsync(existing, cancellationToken).ConfigureAwait(false)
            : null;
        var id = conversation?.Id ?? ConversationId.New();
        if (conversation?.Turns.Count >= _chatOptions.MaxTurnsPerConversation)
        {
            return WithoutResult(JobMatchOutcome.LimitReached, id, _chatOptions.LimitReachedAnswer);
        }

        var usage = new UsageRequest(posting.ClientKey, id) { Kind = UsageKind.Posting };
        var decision = await _usageGuard.CheckAsync(usage, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed)
        {
            // Hand back only an id that is already in the log.
            return WithoutResult(JobMatchOutcome.LimitReached, conversation?.Id, _chatOptions.LimitReachedAnswer);
        }

        var result = read.Requirements.Count == 0
            ? WithoutResult(
                JobMatchOutcome.NoRequirements,
                id,
                "I couldn't find any requirements in that. Try pasting just the list of what they're looking for.",
                read.Skipped)
            : new JobMatchResult(
                JobMatchOutcome.Matched,
                id,
                null,
                await MatchAsync(read.Requirements, usage, activity, timeUp, cancellationToken).ConfigureAwait(false),
                read.Skipped);

        var source = conversation is null ? _chatOptions.ApprovedSource(posting.Source) : null;
        await _log.AppendAsync(id, MatchTurn.Create(_time.GetUtcNow(), text, result), source, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<List<MatchedRequirement>> MatchAsync(
        IReadOnlyList<RequirementLine> requirements, UsageRequest usage, Activity? activity, CancellationToken timeUp, CancellationToken cancellationToken)
    {
        var lines = requirements.Select(r => new AskedLine(r.Text, _queries.MatchLine(r.Text))).ToList();

        // The chat model doesn't need the order of the projects, so the local search finds it meanwhile.
        var asking = _related?.AskAsync(lines, usage, timeUp);
        var closeness = ClosenessFor(lines, cancellationToken);
        var answers = asking is null ? null : await asking.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var matched = requirements.Select((requirement, i) =>
        {
            var picks = answers?.Lines[i];
            var found = closeness[i] is null ? lines[i].Found : _queries.MatchLine(requirement.Text, closeness[i]);
            if (picks is { Demoted.Count: > 0 })
            {
                found = _queries.WithoutSkills(found, picks.Demoted, closeness[i]);
            }

            return new MatchedRequirement(requirement.Text, requirement.NiceToHave, found.Places, found.Projects)
            {
                Related = picks is not null ? _related!.RowsFor(picks, found.Projects, closeness[i]) : null,
            };
        }).ToList();
        if (answers is not null)
        {
            OnRecordTelemetry.RecordRelatedWork(activity, matched, answers.Calls);
        }

        return matched;
    }

    /// <summary>How close each project is to each line, or null for a line that needs no order among projects, or gets none.</summary>
    private IReadOnlyDictionary<string, double>?[] ClosenessFor(List<AskedLine> lines, CancellationToken cancellationToken)
    {
        var closeness = new IReadOnlyDictionary<string, double>?[lines.Count];
        for (var i = 0; i < lines.Count && _search is not null; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A related skill can have several projects on any line, and which skill that is isn't known yet.
            if (_related is null && lines[i].Found.Projects.Count <= 1)
            {
                continue;
            }

            // After a failure, the rest of the posting goes without.
            if (!_search.TryScoreProjects(lines[i].Text, out var scores))
            {
                break;
            }

            closeness[i] = scores;
        }

        return closeness;
    }

    private static bool IsOnlyALink(string text) =>
        !text.Any(char.IsWhiteSpace)
        && (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("www.", StringComparison.OrdinalIgnoreCase));

    private static JobMatchResult WithoutResult(
        JobMatchOutcome outcome, ConversationId? id, string answer, IReadOnlyList<string>? skipped = null) =>
        new(outcome, id, answer, [], skipped ?? []);
}
