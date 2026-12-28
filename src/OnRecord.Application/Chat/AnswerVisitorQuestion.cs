using System.Diagnostics;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

public enum ChatOutcome
{
    /// <summary>The bot answered (which can mean saying something isn't on record).</summary>
    Answered,

    /// <summary>The question was empty or too long.</summary>
    Rejected,

    /// <summary>A usage limit stopped the question before the model was called.</summary>
    LimitReached,

    /// <summary>The model couldn't be reached. Hosts set this; the use case lets the error through.</summary>
    Unavailable,

    /// <summary>
    /// A greeting, thanks or goodbye got its approved reply, without calling the model. A front end shows its starter
    /// questions after it.
    /// </summary>
    SmallTalk,
}

/// <summary>A visitor's question. <see cref="ConversationId"/> is null for the first question of a chat.</summary>
public sealed record VisitorQuestion(string Text, ConversationId? ConversationId, string ClientKey)
{
    /// <summary>
    /// Where the chat started, as the front end read it from the page address (for example <c>?from=newsletter</c>).
    /// Kept only for a new conversation and only when it is one of <see cref="ChatOptions.SourceTags"/>; anything else
    /// is dropped.
    /// </summary>
    public string? Source { get; init; }
}

public sealed record ChatAnswer(
    ChatOutcome Outcome,
    ConversationId? ConversationId,
    string Answer,
    IReadOnlyList<string> Suggestions)
{
    /// <summary>
    /// The roles and projects on the resume page that back the answer, for a front end to link. Empty for anything but
    /// an answer from the record: small talk, approved FAQ replies, declined topics, "not on record" and limits.
    /// </summary>
    public IReadOnlyList<ChatSource> Sources { get; init; } = [];
}

/// <summary>
/// Answers one visitor question: checks the limits, runs the model with the lookup tools until it gives an answer,
/// then logs the turn. The model only words the answer; every fact comes from <see cref="RecordToolbox"/>.
/// </summary>
public sealed class AnswerVisitorQuestion
{
    private readonly IChatModel _model;
    private readonly RecordToolbox _toolbox;
    private readonly IUsageGuard _usageGuard;
    private readonly IConversationLog _log;
    private readonly ChatOptions _options;
    private readonly TimeProvider _time;
    private readonly OnRecordMetrics? _metrics;
    private readonly RecordSearch? _search;
    private readonly string _instructions;
    private readonly RecordWording _wording;
    private readonly string _unknownAnswer;
    private readonly KnowledgeBase _knowledge;
    private readonly HashSet<string> _approvedReplies;
    private readonly HashSet<string> _sourceTags;
    private readonly SemaphoreSlim[] _gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public AnswerVisitorQuestion(
        IChatModel model,
        RecordToolbox toolbox,
        IUsageGuard usageGuard,
        IConversationLog log,
        KnowledgeBase knowledge,
        ChatOptions options,
        TimeProvider? time = null,
        OnRecordMetrics? metrics = null,
        RecordSearch? search = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _toolbox = toolbox ?? throw new ArgumentNullException(nameof(toolbox));
        _usageGuard = usageGuard ?? throw new ArgumentNullException(nameof(usageGuard));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        options.Validate();
        _time = time ?? TimeProvider.System;
        _metrics = metrics;
        _search = search;
        _instructions = ChatInstructions.For(knowledge, options.ExtraInstructions, options.MaxSuggestions);
        _unknownAnswer = knowledge.Policy.UnknownAnswer;
        _wording = new RecordWording(knowledge);
        _sourceTags = (options.SourceTags ?? []).Select(t => t.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

        // Replies the owner wrote word for word. One of these can go out even when no lookup matched the question,
        // for example a declined topic asked about in words its keywords don't cover.
        _approvedReplies = knowledge.Policy.DeclinedTopics.Select(t => t.Response)
            .Concat(knowledge.Faq.Select(f => f.Answer))
            .Select(Normalize)
            .ToHashSet(StringComparer.Ordinal);
    }

    public async Task<ChatAnswer> AskAsync(VisitorQuestion question, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        var started = Stopwatch.GetTimestamp();
        using var activity = OnRecordTelemetry.StartChatAsk();
        var stats = new AskStats();

        try
        {
            var text = question.Text?.Trim() ?? "";
            if (text.Length == 0)
            {
                var rejected = Rejected(question.ConversationId, "Please type a question.");
                RecordOutcome(activity, rejected.Outcome, started, stats);
                return rejected;
            }

            if (text.Length > _options.MaxQuestionLength)
            {
                var rejected = Rejected(question.ConversationId, $"Please keep questions under {_options.MaxQuestionLength} characters.");
                RecordOutcome(activity, rejected.Outcome, started, stats);
                return rejected;
            }

            // One question at a time per conversation, from reading the history to logging the answer, so overlapping
            // follow-ups each see the other's turn and can't both slip past the turn limit. (In this process only: a host
            // that runs several instances needs the log to reject a stale append instead.)
            var gate = question.ConversationId is { } requested ? GateFor(requested) : null;
            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            try
            {
                var answer = await AskSerializedAsync(question, text, stats, cancellationToken).ConfigureAwait(false);
                RecordOutcome(activity, answer.Outcome, started, stats);
                return answer;
            }
            finally
            {
                gate?.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            activity?.SetTag("error.type", ex.GetType().FullName);
            RecordOutcome(activity, ChatOutcome.Unavailable, started, stats);
            throw;
        }
    }

    private void RecordOutcome(Activity? activity, ChatOutcome outcome, long started, AskStats stats) =>
        OnRecordTelemetry.RecordChatOutcome(
            activity,
            _metrics,
            outcome,
            Stopwatch.GetElapsedTime(started),
            stats.Rounds,
            stats.ToolCalls,
            stats.ReservedTokens,
            stats.InputTokens,
            stats.OutputTokens,
            stats.FallbackReason,
            stats.SearchHints);

    private async Task<ChatAnswer> AskSerializedAsync(
        VisitorQuestion question, string text, AskStats stats, CancellationToken cancellationToken)
    {
        // An unknown or expired id starts a fresh conversation rather than failing.
        var conversation = question.ConversationId is { } existing
            ? await _log.GetAsync(existing, cancellationToken).ConfigureAwait(false)
            : null;
        var id = conversation?.Id ?? ConversationId.New();
        var history = conversation?.Turns ?? [];

        // Only a conversation that starts here records where it came from, and only with a tag the owner approved.
        var source = conversation is null ? ApprovedSource(question.Source) : null;

        if (history.Count >= _options.MaxTurnsPerConversation)
        {
            stats.FallbackReason = "max_turns";
            return new ChatAnswer(ChatOutcome.LimitReached, id, _options.LimitReachedAnswer, []);
        }

        // A trigger word gets its approved answer word for word, without the model, the same way small talk does.
        // It comes before small talk, so a message that is both gets the same answer check_question gives.
        if (_toolbox.MatchTrigger(text) is { } triggered)
        {
            var triggeredAnswer = triggered.Entry.Answer.Trim();
            var triggeredTurn = new ConversationTurn(
                _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(triggeredAnswer), []);
            await _log.AppendAsync(id, triggeredTurn, source, cancellationToken).ConfigureAwait(false);
            return new ChatAnswer(ChatOutcome.Answered, id, triggeredAnswer, []);
        }

        // Small talk gets the owner's approved reply. It never reaches the model, so it doesn't count against the
        // question limits or the token budget, and it works when the model is down. It is still logged, so the
        // conversation reads in full.
        if (_toolbox.MatchSmallTalk(text) is { } smallTalk)
        {
            var smallTalkTurn = new ConversationTurn(
                _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(smallTalk.Reply), []);
            await _log.AppendAsync(id, smallTalkTurn, source, cancellationToken).ConfigureAwait(false);
            return new ChatAnswer(ChatOutcome.SmallTalk, id, smallTalk.Reply, []);
        }

        var usageRequest = new UsageRequest(question.ClientKey, id);
        var decision = await _usageGuard.CheckAsync(usageRequest, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed)
        {
            stats.FallbackReason = "usage_limit";
            // Hand back only an id that is already in the log.
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, []);
        }

        var messages = new List<ChatMessage>();
        foreach (var turn in history.TakeLast(Math.Max(0, _options.HistoryTurns)))
        {
            messages.Add(ChatMessage.User(turn.Question));
            messages.Add(ChatMessage.Assistant(turn.Answer));
        }

        // The hints follow the question, so the instructions, tools and history stay the same and can be cached.
        var hints = SearchHints(text);
        stats.SearchHints = hints.Count;
        messages.Add(RecordSearch.Note(hints) is { } note
            ? new ChatMessage(ChatRole.User, [new TextContent(text), new TextContent(note)])
            : ChatMessage.User(text));

        var sources = new AnswerSources(_knowledge, _wording);
        var hinted = new HintedNames(_knowledge, hints);
        var loop = await RunToolLoopAsync(usageRequest, messages, new EvidenceCheck(_toolbox, _wording, hinted, _unknownAnswer, text), sources, stats, cancellationToken).ConfigureAwait(false);
        if (loop.BudgetSpent)
        {
            stats.FallbackReason = "budget_spent";
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, []);
        }

        var (answer, suggestions) = ChatInstructions.SplitSuggestions(loop.Text, _options.MaxSuggestions);
        suggestions = [.. suggestions.Where(s => hinted.OnlyHinted(s).Count == 0)];
        if (answer.Length == 0)
        {
            stats.FallbackReason ??= "empty_answer";
            (answer, suggestions) = (_unknownAnswer, []);
        }

        // Only an answer worded from the record gets sources; a fallback or a word-for-word approved reply doesn't.
        var normalized = Normalize(answer);
        var cited = loop.Backed && !_approvedReplies.Contains(normalized) && normalized != Normalize(_unknownAnswer)
            ? sources.For(answer, text, _options.MaxSources)
            : [];

        var turnToLog = new ConversationTurn(
            _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(answer), loop.ToolsCalled);
        await _log.AppendAsync(id, turnToLog, source, cancellationToken).ConfigureAwait(false);
        return new ChatAnswer(ChatOutcome.Answered, id, answer, suggestions) { Sources = cited };
    }

    /// <summary>
    /// Where to look for this question. A question that may have an approved or declined answer gets no hints, so
    /// nothing pulls the model away from that answer.
    /// </summary>
    private IReadOnlyList<SearchHint> SearchHints(string question) =>
        _search is null || _toolbox.CheckQuestion(question).Candidates.Count > 0 ? [] : _search.Find(question);

    private SourceTag? ApprovedSource(string? text) =>
        SourceTag.TryParse(text, out var tag) && _sourceTags.Contains(tag.Value.Value) ? tag : null;

    private sealed class AskStats
    {
        public int Rounds;
        public int ToolCalls;
        public long ReservedTokens;
        public long InputTokens;
        public long OutputTokens;
        public string? FallbackReason;
        public int SearchHints;
    }

    /// <summary><see cref="Backed"/> is true when <see cref="Text"/> is the model's own answer and passed the evidence check.</summary>
    private sealed record LoopResult(string Text, IReadOnlyList<string> ToolsCalled, bool BudgetSpent = false, bool Backed = false);

    private async Task<LoopResult> RunToolLoopAsync(
        UsageRequest usageRequest, List<ChatMessage> messages, EvidenceCheck evidence, AnswerSources sources, AskStats stats, CancellationToken cancellationToken)
    {
        var toolsCalled = new List<string>();
        var sentBack = false;
        for (var round = 0; ; round++)
        {
            var request = new ChatRequest(_instructions, messages, _toolbox.Tools);
            var reply = await CallModelAsync(usageRequest, request, round + 1, stats, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                return new LoopResult("", toolsCalled, BudgetSpent: true);
            }

            var calls = reply.ToolCalls.ToList();
            switch (reply.StopReason)
            {
                case ChatStopReason.Refused:
                    stats.FallbackReason = "refused";
                    return new LoopResult(_unknownAnswer, toolsCalled);
                case ChatStopReason.TooLong:
                    stats.FallbackReason = "too_long";
                    // A cut-off answer (or a cut-off tool call) is never shown or logged as if it were complete.
                    return new LoopResult(_options.TooLongAnswer, toolsCalled);
                case ChatStopReason.ToolCalls when calls.Count > 0:
                    break;
                default:
                    // Only an answer backed by the record goes to the visitor; otherwise the policy's fallback.
                    var body = Normalize(ChatInstructions.SplitSuggestions(reply.Text, 0).Answer);
                    var accepted = evidence.Accepts(body, out var problem) || _approvedReplies.Contains(body);
                    if (!accepted && problem is not null && !sentBack && round + problem.Rounds < _options.MaxToolRounds)
                    {
                        // The answer describes a project that is on record but that no lookup returned, names something
                        // only a search hint mentioned, or credits a project with another one's work. The visitor never
                        // sees this draft; the model gets one chance to look it up and answer from that, if there are
                        // rounds left.
                        sentBack = true;
                        messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
                        messages.Add(ChatMessage.User(problem.Note));
                        continue;
                    }

                    if (!accepted)
                    {
                        stats.FallbackReason = "unbacked";
                    }

                    return new LoopResult(accepted ? reply.Text : _unknownAnswer, toolsCalled, Backed: accepted);
            }

            if (round + 1 >= _options.MaxToolRounds)
            {
                stats.FallbackReason = "max_rounds";
                return new LoopResult(_unknownAnswer, toolsCalled);
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
            var results = new List<ChatContent>(calls.Count);
            foreach (var call in calls)
            {
                toolsCalled.Add(call.Name);
                stats.ToolCalls++;
                var (result, value) = _toolbox.Execute(call);
                evidence.Add(call, result, value);
                sources.Add(value);
                results.Add(result);
            }

            // All results go back in one message, so the model keeps making parallel calls.
            messages.Add(new ChatMessage(ChatRole.User, results));
        }
    }

    /// <summary>Reserves budget for one model call, makes it and settles the reservation. Null when the budget is spent.</summary>
    private async Task<ChatModelReply?> CallModelAsync(
        UsageRequest usageRequest, ChatRequest request, int round, AskStats stats, CancellationToken cancellationToken)
    {
        var estimatedTokens = EstimateTokens(request);
        var reservation = await _usageGuard.ReserveAsync(usageRequest, estimatedTokens, cancellationToken).ConfigureAwait(false);
        if (reservation is null)
        {
            return null;
        }

        stats.Rounds++;
        stats.ReservedTokens += reservation.Tokens;
        _metrics?.RecordTokenReservation(reservation.Tokens);

        using var modelActivity = OnRecordTelemetry.StartModelCall(round, reservation.Tokens);

        ChatModelReply reply;
        try
        {
            reply = await _model.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            modelActivity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            modelActivity?.SetTag("error.type", ex.GetType().FullName);
            // Failed or cancelled: the provider may still have billed it, so settle the full reservation on its own
            // day. Settling (rather than leaving it open) keeps a failure from holding budget forever.
            await _usageGuard.SettleAsync(reservation, new ChatUsage(reservation.Tokens, 0), CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }

        stats.InputTokens += reply.Usage.InputTokens;
        stats.OutputTokens += reply.Usage.OutputTokens;
        OnRecordTelemetry.RecordModelUsage(modelActivity, _metrics, reply.Usage, reply.StopReason);

        // If a provider omitted usage (for example a local or OpenAI-compatible server), settle the full
        // reservation so the daily token budget still holds.
        var settledUsage = reply.UsageReported ? reply.Usage : new ChatUsage(reservation.Tokens, 0);
        await _usageGuard.SettleAsync(reservation, settledUsage, CancellationToken.None).ConfigureAwait(false);
        return reply;
    }

    /// <summary>Tokens reserved per call for the provider's own framing: its tool-use prompt, roles and tool schemas.</summary>
    internal const int CallOverheadTokens = 1_000;

    /// <summary>Tokens reserved per content block for its framing.</summary>
    internal const int BlockOverheadTokens = 16;

    /// <summary>
    /// An upper bound on one call's tokens, not an average: one input token per UTF-8 byte (a byte-level tokenizer
    /// never needs more), framing overheads, and the model's full output allowance (which includes its reasoning).
    /// Settling then swaps this for the real, much smaller, usage.
    /// </summary>
    internal long EstimateTokens(ChatRequest request)
    {
        static long Bytes(string text) => System.Text.Encoding.UTF8.GetByteCount(text);

        long tokens = CallOverheadTokens + Bytes(request.Instructions);
        foreach (var tool in request.Tools)
        {
            tokens += BlockOverheadTokens + Bytes(tool.Name) + Bytes(tool.Description) + Bytes(tool.InputSchema.GetRawText());
        }

        foreach (var message in request.Messages)
        {
            foreach (var content in message.Content)
            {
                tokens += BlockOverheadTokens + content switch
                {
                    TextContent t => Bytes(t.Text),
                    ToolCallContent c => Bytes(c.Id) + Bytes(c.Name) + Bytes(c.Arguments.GetRawText()),
                    ToolResultContent r => Bytes(r.CallId) + Bytes(r.Result),
                    ProviderContent p => Bytes(p.Data),
                    _ => 0,
                };
            }
        }

        return tokens + _model.MaxOutputTokens;
    }

    private SemaphoreSlim GateFor(ConversationId id) =>
        _gates[(int)((uint)StringComparer.Ordinal.GetHashCode(id.Value) % (uint)_gates.Length)];

    private static ChatAnswer Rejected(ConversationId? id, string message) => new(ChatOutcome.Rejected, id, message, []);

    internal static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Decides whether a final answer is backed by the record. The engine runs the policy check on the visitor's own
    /// words, so a model that paraphrases the question can't drop a keyword. An answer is accepted when:
    /// <list type="bullet">
    /// <item>the model's check_question calls returned every candidate the visitor's own question triggers, and</item>
    /// <item>another lookup found something, or, when the check is the only evidence, the answer is one of the
    /// candidate replies word for word, and</item>
    /// <item>the answer doesn't describe a project the lookups never returned, or credit one project with
    /// another's work (<see cref="RecordWording"/>), and</item>
    /// <item>the answer names nothing that only a search hint mentioned (<see cref="HintedNames"/>).</item>
    /// </list>
    /// The not-on-record reply itself needs only the check and a lookup, whatever the lookup found.
    /// </summary>
    private sealed class EvidenceCheck
    {
        /// <summary>What to tell the model about a draft, and how many more model calls it needs to put it right.</summary>
        public sealed record Problem(string Note, int Rounds);

        private readonly RecordToolbox _toolbox;
        private readonly RecordWording _wording;
        private readonly HintedNames _hinted;
        private readonly string _unknownAnswer;
        private readonly HashSet<string> _required;
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly HashSet<string> _candidateReplies = new(StringComparer.Ordinal);
        private readonly HashSet<string> _returned = new(StringComparer.Ordinal);
        private readonly HashSet<string> _opened = new(StringComparer.Ordinal);
        private readonly HashSet<string> _listed = new(StringComparer.Ordinal);
        private bool _checked;
        private bool _lookedUp;
        private bool _found;

        public EvidenceCheck(RecordToolbox toolbox, RecordWording wording, HintedNames hinted, string unknownAnswer, string question)
        {
            _toolbox = toolbox;
            _wording = wording;
            _hinted = hinted;
            _unknownAnswer = Normalize(unknownAnswer);
            _required = Keys(toolbox.CheckQuestion(question)).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>Adds one lookup: what the model was sent, and the lookup's own result object (null on an error).</summary>
        public void Add(ToolCallContent call, ToolResultContent result, object? value)
        {
            if (result.IsError)
            {
                return;
            }

            if (call.Name != RecordToolText.CheckQuestion)
            {
                _lookedUp = true;
                if (value is not null && RecordToolbox.FoundSomething(value))
                {
                    _found = true;
                    var texts = RecordWording.TextsReturned(value);
                    _returned.UnionWith(texts.SelectMany(RecordWording.Words));
                    _hinted.Returned(texts);
                    _listed.UnionWith(AnswerSources.ListedProjects(value));
                    if (value is ProjectDetail project)
                    {
                        _opened.Add(project.Id);
                    }
                }

                return;
            }

            if (call.Arguments.ValueKind == System.Text.Json.JsonValueKind.Object
                && call.Arguments.TryGetProperty("question", out var asked)
                && asked.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var check = _toolbox.CheckQuestion(asked.GetString()!);
                _checked = true;
                _seen.UnionWith(Keys(check));
                _candidateReplies.UnionWith(check.Candidates.Select(c => Normalize(c.Reply)));

                // The replies only, not the question the result repeats: the model wrote that itself.
                foreach (var candidate in check.Candidates)
                {
                    _returned.UnionWith(RecordWording.Words(candidate.Reply));
                }

                _hinted.Returned(check.Candidates.Select(c => c.Reply));
            }
        }

        /// <param name="normalizedAnswer">The answer, without its suggestions.</param>
        /// <param name="problem">What to tell the model when something in the answer has the wrong lookup, or none, behind it.</param>
        public bool Accepts(string normalizedAnswer, out Problem? problem)
        {
            problem = null;
            if (!_checked || !_required.IsSubsetOf(_seen))
            {
                return false;
            }

            if (_candidateReplies.Contains(normalizedAnswer) || (_lookedUp && normalizedAnswer == _unknownAnswer))
            {
                return true;
            }

            if (_lookedUp)
            {
                // Both at once: the model gets only one chance to put a draft right.
                var missing = _wording.ProjectNotLookedUp(normalizedAnswer, _returned);
                var hinted = _hinted.OnlyHinted(normalizedAnswer);
                problem = missing is not null || hinted.Count > 0
                    ? new Problem(ChatInstructions.LookUpFirst(missing, hinted), Rounds: 2)
                    : _wording.Miscredited(normalizedAnswer, _opened, _listed) is (var named, var source)
                        ? new Problem(ChatInstructions.CreditTheRightProject(named, source), Rounds: 1)
                        : null;
            }

            return _found && problem is null;
        }

        private static IEnumerable<string> Keys(QuestionCheck check) =>
            check.Candidates.Select(c => $"{c.Kind}:{c.FaqQuestion ?? c.DeclinedTopic}");
    }
}
