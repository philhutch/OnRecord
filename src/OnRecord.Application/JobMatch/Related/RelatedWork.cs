using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.JobMatch.Related;

/// <summary>
/// Lets the chat model find work on record that a posting asks for in other words, or that is close to it. The model only points: it
/// answers with names and numbers from the record, and everything in a <see cref="RelatedRow"/> is copied from there. A long posting goes
/// out in several calls at the same time.
/// </summary>
public sealed class RelatedWork
{
    /// <summary>The most lines in one call. More take much longer, and fewer cost more without being faster.</summary>
    internal const int LinesPerCall = 10;

    private readonly RecordQueries _queries;
    private readonly MeteredModel _model;
    private readonly RelatedWorkPrompt _prompt;
    private readonly RelatedPicks _picks;
    private readonly Action<Exception>? _onFailure;

    /// <summary>Reads the whole record, so make one per knowledge folder and keep it.</summary>
    /// <param name="onFailure">Called when a call fails. Its lines then go without related work.</param>
    public RelatedWork(
        KnowledgeBase knowledge,
        RecordQueries queries,
        IChatModel model,
        IUsageGuard usageGuard,
        RelatedWorkOptions options,
        OnRecordMetrics? metrics = null,
        Action<Exception>? onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(options);
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _model = new MeteredModel(model, usageGuard, metrics);
        options.Validate();
        var sentences = RecordSentences.Of(knowledge);
        _prompt = new RelatedWorkPrompt(knowledge, queries, sentences, options.MaxOutputTokens);
        _picks = new RelatedPicks(knowledge, sentences);
        _onFailure = onFailure;
    }

    /// <summary>
    /// Asks about all of the lines, and returns the picks for each, or null for a line that has no answer: its call failed, didn't fit in the
    /// budget or wasn't back in time, or the answer left it out. It never waits past <paramref name="timeUp"/>, also not for a model or a
    /// store that doesn't stop.
    /// </summary>
    internal async Task<RelatedAnswers> AskAsync(IReadOnlyList<AskedLine> lines, UsageRequest usage, CancellationToken timeUp)
    {
        var calls = Split(lines, LinesPerCall).Select((asked, i) => new Call(asked, i + 1)).ToList();
        var asking = Task.WhenAll(calls.Select(call => AskAsync(call, usage, timeUp)));
        try
        {
            await asking.WaitAsync(timeUp).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The answers that are back count. The other calls stop by themselves and are charged in full.
        }

        return new RelatedAnswers([.. calls.SelectMany(call => call.Picks ?? new LinePicks?[call.Lines.Count])], [.. calls.Select(call => call.Use)]);
    }

    /// <summary>The rows for one line.</summary>
    /// <param name="found">The projects that its own words match, best first.</param>
    /// <param name="closeness">How close each project is to the line, as for <see cref="RecordQueries.MatchLine"/>.</param>
    internal IReadOnlyList<RelatedRow> RowsFor(LinePicks picks, IReadOnlyList<ShowingProject> found, IReadOnlyDictionary<string, double>? closeness) =>
    [
        .. RowsOf(RelatedLink.Related, picks.Related, found, closeness),
        .. picks.Roles.Count > 0 ? [new RelatedRow(RelatedLink.Related, [], null, [.. picks.Roles.Select(r => SourceFor(r, $"{r.Employer}, {YearsOf(r)}"))], [])] : (RelatedRow[])[],
        .. RowsOf(RelatedLink.Closest, picks.Closest, found, closeness),
    ];

    private async Task AskAsync(Call call, UsageRequest usage, CancellationToken timeUp)
    {
        try
        {
            var reply = await _model.CallAsync(usage, _prompt.For(call.Lines), call.Number, call.Use, timeUp).ConfigureAwait(false);
            if (reply is not null)
            {
                call.Picks = _picks.Read(reply.Reply, call.Lines);
                await reply.Settling.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (timeUp.IsCancellationRequested)
        {
        }
#pragma warning disable CA1031 // This part is optional: whatever goes wrong here, the visitor still gets the matching words.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _onFailure?.Invoke(ex);
        }
    }

    /// <summary>As few parts as the size allows, as even as they can be: 11 lines give 6 and 5.</summary>
    internal static IEnumerable<IReadOnlyList<T>> Split<T>(IReadOnlyList<T> all, int size)
    {
        var parts = (all.Count + size - 1) / size;
        var (length, longer) = parts == 0 ? (0, 0) : Math.DivRem(all.Count, parts);
        for (var (part, start) = (0, 0); part < parts; part++)
        {
            var end = start + length + (part < longer ? 1 : 0);
            yield return [.. all.Skip(start).Take(end - start)];
            start = end;
        }
    }

    /// <summary>
    /// A row for the skills with their projects, and the sentence on it when it comes from one of those. A sentence from other work gets a
    /// row of its own.
    /// </summary>
    private IEnumerable<RelatedRow> RowsOf(
        RelatedLink link, KindPicks picks, IReadOnlyList<ShowingProject> found, IReadOnlyDictionary<string, double>? closeness)
    {
        var sentence = picks.Sentence;
        var isShown = sentence?.Project is { } from && picks.Skills.Any(s => s.EvidenceProjectIds.Contains(from.Id));
        if (picks.Skills.Count > 0)
        {
            yield return new RelatedRow(
                link,
                [.. picks.Skills.Select(s => s.Name)],
                isShown ? sentence!.Text : null,
                [.. ProjectsFor(picks.Skills, isShown ? sentence!.Project : null, found, closeness)],
                [.. picks.Skills.Where(s => s.Note is not null).Select(s => new SkillNote(s.Name, s.Note!))]);
        }

        if (sentence is not null && !isShown)
        {
            var source = sentence.Project is { } project
                ? new RelatedSource(ChatSourceKind.Project, project.Id, project.Title, [])
                : SourceFor(sentence.Role, sentence.Role.Employer);
            yield return new RelatedRow(link, [], sentence.Text, [source], []);
        }
    }

    /// <summary>
    /// The projects that show the skills: the one that the sentence comes from, then the others in their usual order. One that is in view on
    /// the line already is only there when the sentence comes from it, or when a skill has no other.
    /// </summary>
    private IEnumerable<RelatedSource> ProjectsFor(
        IReadOnlyList<Skill> skills, Project? quoted, IReadOnlyList<ShowingProject> found, IReadOnlyDictionary<string, double>? closeness)
    {
        var inView = found.Take(MatchedRequirement.ProjectsInView(found)).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var showing = _queries.ProjectsShowing(skills, closeness).OrderByDescending(p => p.Id == quoted?.Id).ToList();
        var kept = showing.Where(p => p.Id == quoted?.Id || !inView.Contains(p.Id)).ToHashSet();
        foreach (var skill in skills.Where(s => !kept.Any(p => p.Skills.Contains(s.Name))))
        {
            if (showing.Find(p => p.Skills.Contains(skill.Name)) is { } only)
            {
                kept.Add(only);
            }
        }

        return showing.Where(kept.Contains).Select(p => new RelatedSource(ChatSourceKind.Project, p.Id, p.Title, p.Skills));
    }

    private static RelatedSource SourceFor(Role role, string title) => new(ChatSourceKind.Role, role.Id, title, []);

    private static string YearsOf(Role role) =>
        role.End?.Year == role.Start.Year ? $"{role.Start.Year}" : $"{role.Start.Year} to {role.End?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "now"}";

    private sealed class Call(IReadOnlyList<AskedLine> lines, int number)
    {
        private volatile LinePicks?[]? _picks;

        public IReadOnlyList<AskedLine> Lines { get; } = lines;

        public int Number { get; } = number;

        public ModelUse Use { get; } = new();

        /// <summary>Set once, in one step, because a result can be put together while the call still runs.</summary>
        public LinePicks?[]? Picks
        {
            get => _picks;
            set => _picks = value;
        }
    }
}

/// <summary>The picks for each line of a posting, null where there is no answer, and what each call used.</summary>
internal sealed record RelatedAnswers(IReadOnlyList<LinePicks?> Lines, IReadOnlyList<ModelUse> Calls);
