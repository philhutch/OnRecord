using System.Diagnostics;
using OnRecord.Application.JobMatch;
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

public enum ChatReplyKind
{
    Record,
    Approved,
    Declined,
    SmallTalk,
    Unknown,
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

    /// <summary>BCP-47 language tag of <see cref="Answer"/> (the record's language unless translated for the visitor).</summary>
    public string Language { get; init; } = LanguageTags.Default;

    /// <summary>Pre-translation classification of the verified reply, used by evaluations.</summary>
    internal ChatReplyKind ReplyKind { get; init; } = ChatReplyKind.Record;

    /// <summary>The verified record-language draft before translation, or null when not translated.</summary>
    internal string? RecordDraft { get; init; }

    /// <summary>True when an isolated translation call produced <see cref="Answer"/>.</summary>
    internal bool Translated { get; init; }

    /// <summary>Experiment for #167: both checks' verdicts on every draft of this turn.</summary>
    internal IReadOnlyList<DraftVerdict> Verdicts { get; init; } = [];

    /// <summary>Trial: what a second call says about every draft of this turn.</summary>
    internal IReadOnlyList<SecondLookVerdict> SecondLooks { get; init; } = [];

    /// <summary>True when the translator flagged that a draft was not written in the record's language.</summary>
    internal bool DraftWrongLanguage { get; init; }
}

/// <summary>
/// Answers one visitor question: checks the limits, runs the model with the lookup tools until it gives an answer,
/// then logs the turn. The model only words the answer; every fact comes from <see cref="RecordToolbox"/>.
/// </summary>
public sealed class AnswerVisitorQuestion
{
    private readonly MeteredModel _model;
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
    private readonly string _normalizedUnknown;
    private readonly string _recordLanguage;
    private readonly AnswerTranslator _translator;
    private readonly KnowledgeBase _knowledge;
    private readonly HashSet<string> _smallTalkReplies;
    private readonly HashSet<string> _faqReplies;
    private readonly HashSet<string> _declinedReplies;
    private readonly HashSet<string> _approvedReplies;
    private readonly ConversationGates _gates;

    /// <summary>The normalized BCP-47 language tag of the knowledge base.</summary>
    public string RecordLanguage => _recordLanguage;

    public AnswerVisitorQuestion(
        IChatModel model,
        RecordToolbox toolbox,
        IUsageGuard usageGuard,
        IConversationLog log,
        KnowledgeBase knowledge,
        ChatOptions options,
        TimeProvider? time = null,
        OnRecordMetrics? metrics = null,
        RecordSearch? search = null,
        ConversationGates? gates = null)
    {
        _model = new MeteredModel(model, usageGuard, metrics);
        _toolbox = toolbox ?? throw new ArgumentNullException(nameof(toolbox));
        _usageGuard = usageGuard ?? throw new ArgumentNullException(nameof(usageGuard));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        options.Validate();
        _time = time ?? TimeProvider.System;
        _metrics = metrics;
        _search = search;
        _gates = gates ?? new ConversationGates();
        _recordLanguage = LanguageTags.TryNormalize(knowledge.Profile.Language, out var lang) ? lang : LanguageTags.Default;
        _translator = new AnswerTranslator(_model, knowledge);
        _instructions = ChatInstructions.For(knowledge, options.ExtraInstructions, options.MaxSuggestions, hasSearch: _toolbox.HasSearch);
        _unknownAnswer = knowledge.Policy.UnknownAnswer;
        _normalizedUnknown = Normalize(_unknownAnswer);
        _wording = new RecordWording(knowledge);
        if (options.RecordQuotedEvidence)
        {
            _instructions += "\n" + QuotedEvidence.Instructions(knowledge.Profile.Name);
        }

        // Replies the owner wrote word for word. One of these can go out even when no lookup matched the question,
        // for example a declined topic asked about in words its keywords don't cover, or small talk in another language.
        _declinedReplies = knowledge.Policy.DeclinedTopics.Select(t => Normalize(t.Response)).ToHashSet(StringComparer.Ordinal);
        _faqReplies = knowledge.Faq.Select(f => Normalize(f.Answer)).ToHashSet(StringComparer.Ordinal);
        _smallTalkReplies = knowledge.Policy.SmallTalk.Select(s => Normalize(s.Reply)).ToHashSet(StringComparer.Ordinal);
        _approvedReplies = _declinedReplies
            .Concat(_faqReplies)
            .Concat(_smallTalkReplies)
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

            using var gate = await _gates.EnterAsync(question.ConversationId, cancellationToken).ConfigureAwait(false);
            var answer = await AskSerializedAsync(question, text, stats, cancellationToken).ConfigureAwait(false);
            RecordOutcome(activity, answer.Outcome, started, stats);
            return answer;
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
            stats.Model.Calls,
            stats.ToolCalls,
            stats.Model.ReservedTokens,
            stats.Model.InputTokens,
            stats.Model.OutputTokens,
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
        var source = conversation is null ? _options.ApprovedSource(question.Source) : null;

        if (history.Count >= _options.MaxTurnsPerConversation)
        {
            stats.FallbackReason = "max_turns";
            return new ChatAnswer(ChatOutcome.LimitReached, id, _options.LimitReachedAnswer, [])
            {
                Language = LanguageTags.Default,
                ReplyKind = ChatReplyKind.Unknown,
            };
        }

        // A trigger word gets its approved answer word for word, without the model, the same way small talk does.
        // It comes before small talk, so a message that is both gets the same answer check_question gives.
        if (_toolbox.MatchTrigger(text) is { } triggered)
        {
            var triggeredAnswer = triggered.Entry.Answer.Trim();
            var triggeredTurn = new ConversationTurn(
                _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(triggeredAnswer), []);
            await _log.AppendAsync(id, triggeredTurn, source, cancellationToken).ConfigureAwait(false);
            return new ChatAnswer(ChatOutcome.Answered, id, triggeredAnswer, [])
            {
                Language = _recordLanguage,
                ReplyKind = ChatReplyKind.Approved,
            };
        }

        // Small talk gets the owner's approved reply. It never reaches the model, so it doesn't count against the
        // question limits or the token budget, and it works when the model is down. It is still logged, so the
        // conversation reads in full.
        if (_toolbox.MatchSmallTalk(text) is { } smallTalk)
        {
            var smallTalkTurn = new ConversationTurn(
                _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(smallTalk.Reply), []);
            await _log.AppendAsync(id, smallTalkTurn, source, cancellationToken).ConfigureAwait(false);
            return new ChatAnswer(ChatOutcome.SmallTalk, id, smallTalk.Reply, [])
            {
                Language = _recordLanguage,
                ReplyKind = ChatReplyKind.SmallTalk,
            };
        }

        var usageRequest = new UsageRequest(question.ClientKey, id);
        var decision = await _usageGuard.CheckAsync(usageRequest, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed)
        {
            stats.FallbackReason = "usage_limit";
            // Hand back only an id that is already in the log.
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, [])
            {
                Language = LanguageTags.Default,
                ReplyKind = ChatReplyKind.Unknown,
            };
        }

        var messages = new List<ChatMessage>();
        foreach (var turn in history.Select(MatchTurn.ForHistory).OfType<ConversationTurn>().TakeLast(Math.Max(0, _options.HistoryTurns)))
        {
            messages.Add(ChatMessage.User(turn.Question));
            messages.Add(ChatMessage.Assistant(turn.Answer));
        }

        // The note follows the question, so the instructions, tools and history stay the same and can be cached.
        var note = SearchNote(text, stats);
        messages.Add(note.Text is null
            ? ChatMessage.User(text)
            : new ChatMessage(ChatRole.User, [new TextContent(text), new TextContent(note.Text)]));

        var sources = new AnswerSources(_knowledge, _wording);
        var loop = await RunToolLoopAsync(usageRequest, messages, new EvidenceCheck(_toolbox, _wording, _unknownAnswer, _recordLanguage, text), sources, note, stats, cancellationToken).ConfigureAwait(false);
        if (loop.BudgetSpent)
        {
            stats.FallbackReason = "budget_spent";
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, [])
            {
                Language = LanguageTags.Default,
                ReplyKind = ChatReplyKind.Unknown,
            };
        }

        if (loop.Answer.Length == 0)
        {
            stats.FallbackReason ??= "empty_answer";
            loop = loop with
            {
                Answer = _unknownAnswer,
                DraftAnswer = _unknownAnswer,
                Suggestions = [],
                Language = _recordLanguage,
                ReplyKind = ChatReplyKind.Unknown,
                Backed = false,
                Translated = false,
            };
        }

        var isSmallTalk = loop.Backed && loop.ReplyKind == ChatReplyKind.SmallTalk;

        // Only an answer worded from the record gets sources; a fallback or a word-for-word approved reply doesn't.
        // Sources match against the verified record-language draft so translated answers still cite the right projects.
        var cited = loop.Backed && loop.ReplyKind == ChatReplyKind.Record
            ? sources.For(loop.DraftAnswer, text, _options.MaxSources)
            : [];

        var suggestions = isSmallTalk ? [] : loop.Suggestions;
        var historyNote = loop.Translated ? TranscriptRedactor.Redact(loop.DraftAnswer) : null;
        var turnToLog = new ConversationTurn(
            _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(loop.Answer), loop.ToolsCalled)
        {
            HistoryNote = historyNote,
        };
        await _log.AppendAsync(id, turnToLog, source, cancellationToken).ConfigureAwait(false);
        return new ChatAnswer(isSmallTalk ? ChatOutcome.SmallTalk : ChatOutcome.Answered, id, loop.Answer, suggestions)
        {
            Sources = cited,
            Language = loop.Language,
            ReplyKind = loop.ReplyKind,
            RecordDraft = loop.Translated ? loop.DraftAnswer : null,
            Translated = loop.Translated,
            DraftWrongLanguage = loop.DraftWrongLanguage,
            Verdicts = stats.Verdicts,
            SecondLooks = stats.SecondLooks,
        };
    }

    /// <summary>
    /// Where to look for this question. A question that may have an approved or declined answer isn't searched, so
    /// nothing pulls the model away from that answer. A failed search gets no note either: it found out nothing.
    /// </summary>
    private HintNote SearchNote(string question, AskStats stats)
    {
        if (_search is null || _toolbox.CheckQuestion(question).Candidates.Count > 0)
        {
            return _toolbox.HasSearch ? HintNote.Empty(_knowledge) : HintNote.None;
        }

        if (!_search.TryFind(question, out var hints))
        {
            return _toolbox.HasSearch ? HintNote.Empty(_knowledge) : HintNote.None;
        }

        stats.SearchHints = hints.Count;
        return new HintNote(_knowledge, hints, _toolbox.SkillsNamedIn(question), _toolbox.HasSearch);
    }

    private sealed class AskStats
    {
        public readonly ModelUse Model = new();
        public int ToolCalls;
        public string? FallbackReason;
        public readonly List<DraftVerdict> Verdicts = [];
        public readonly List<SecondLookVerdict> SecondLooks = [];
        public int SearchHints;
    }

    /// <summary><see cref="Backed"/> is true when the draft is the model's own answer and passed the evidence check.</summary>
    private sealed record LoopResult(
        string Answer,
        string DraftAnswer,
        IReadOnlyList<string> Suggestions,
        IReadOnlyList<string> ToolsCalled,
        string Language,
        ChatReplyKind ReplyKind,
        bool BudgetSpent = false,
        bool Backed = false,
        bool Translated = false,
        bool DraftWrongLanguage = false);

    private async Task<LoopResult> RunToolLoopAsync(
        UsageRequest usageRequest, List<ChatMessage> messages, EvidenceCheck evidence, AnswerSources sources, HintNote note, AskStats stats, CancellationToken cancellationToken)
    {
        var toolsCalled = new List<string>();
        var sentBack = false;
        var sentBackLanguage = false;
        var quotes = new QuotedEvidence(_knowledge, _wording);
        var lookups = new List<string>();
        var projects = new HashSet<string>(StringComparer.Ordinal);
        for (var round = 0; ; round++)
        {
            var request = new ChatRequest(_instructions, messages, _toolbox.Tools);
            var answered = await _model.CallAsync(usageRequest, request, round + 1, stats.Model, cancellationToken).ConfigureAwait(false);
            if (answered is null)
            {
                return new LoopResult("", "", [], toolsCalled, _recordLanguage, ChatReplyKind.Unknown, BudgetSpent: true);
            }

            await answered.Settling.ConfigureAwait(false);
            var reply = answered.Reply;

            var calls = reply.ToolCalls.ToList();
            switch (reply.StopReason)
            {
                case ChatStopReason.Refused:
                    stats.FallbackReason = "refused";
                    return await FallbackUnknownAsync(evidence.VisitorLanguage, toolsCalled, usageRequest, stats, cancellationToken).ConfigureAwait(false);
                case ChatStopReason.TooLong:
                    stats.FallbackReason = "too_long";
                    // A cut-off answer (or a cut-off tool call) is never shown or logged as if it were complete.
                    return new LoopResult(_options.TooLongAnswer, _options.TooLongAnswer, [], toolsCalled, LanguageTags.Default, ChatReplyKind.Unknown);
                case ChatStopReason.ToolCalls when calls.Count > 0:
                    break;
                default:
                    var (text, quoted) = QuotedEvidence.Split(reply.Text);

                    // Only an answer backed by the record goes to the visitor; otherwise the policy's fallback.
                    var (draftAnswer, draftSuggestions) = ChatInstructions.SplitSuggestions(text, _options.MaxSuggestions);
                    var targetLanguage = evidence.VisitorLanguage;
                    var body = Normalize(draftAnswer);
                    EvidenceCheck.Problem? problem = null;
                    var accepted = body.Length > 0 && (evidence.Accepts(body, out problem) || _approvedReplies.Contains(body));
                    if (ClassifyReply(body) == ChatReplyKind.Record)
                    {
                        stats.Verdicts.Add(quotes.Check(draftAnswer, quoted, accepted, problem?.Note));
                        if (_options.RecordSecondLook)
                        {
                            await SecondLookAsync(draftAnswer, accepted, problem is not null, evidence, projects.Count > 1, lookups, usageRequest, stats, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    if (!accepted && problem is not null && !sentBack && round + problem.Rounds < _options.MaxToolRounds)
                    {
                        // The answer describes a project that is on record but that no lookup returned, or credits a
                        // project with another one's work. The visitor never sees this draft; the model gets one chance
                        // to look the project up and answer from it, if there are rounds left for that.
                        sentBack = true;
                        messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
                        messages.Add(ChatMessage.User(problem.Note));
                        continue;
                    }

                    if (!accepted
                        && !evidence.LookedUp
                        && body.Length > 0
                        && targetLanguage is not null
                        && !LanguageTags.SameLanguageAndScript(targetLanguage, _recordLanguage)
                        && !sentBackLanguage
                        && round + 1 < _options.MaxToolRounds)
                    {
                        // On a foreign-language turn, an unbacked draft is often an approved FAQ or small-talk reply
                        // translated inline instead of quoted word for word in the record's language. Give the model
                        // one chance to emit the exact record-language reply (or look the work up) before falling back.
                        sentBackLanguage = true;
                        messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
                        messages.Add(ChatMessage.User(ChatInstructions.UnbackedForeignDraft(_recordLanguage)));
                        continue;
                    }

                    if (!accepted)
                    {
                        stats.FallbackReason = "unbacked";
                        return await FallbackUnknownAsync(targetLanguage, toolsCalled, usageRequest, stats, cancellationToken).ConfigureAwait(false);
                    }

                    var replyKind = ClassifyReply(body);
                    var needsTranslation = targetLanguage is not null
                        && !LanguageTags.SameLanguageAndScript(targetLanguage, _recordLanguage);
                    if (!needsTranslation)
                    {
                        var sameLangSuggestions = replyKind == ChatReplyKind.SmallTalk ? [] : draftSuggestions;
                        return new LoopResult(draftAnswer, draftAnswer, sameLangSuggestions, toolsCalled, _recordLanguage, replyKind, Backed: true);
                    }

                    if (replyKind == ChatReplyKind.Record)
                    {
                        var translated = await _translator.TranslateWorkAsync(
                            draftAnswer, draftSuggestions, targetLanguage!, usageRequest, stats.Model, cancellationToken).ConfigureAwait(false);
                        switch (translated.Status)
                        {
                            case WorkTranslationStatus.Translated:
                                return new LoopResult(
                                    translated.Answer!, draftAnswer, translated.Suggestions, toolsCalled, targetLanguage!, replyKind, Backed: true, Translated: true);
                            case WorkTranslationStatus.NotInRecordLanguage:
                                if (!sentBackLanguage && round + 1 < _options.MaxToolRounds)
                                {
                                    sentBackLanguage = true;
                                    messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
                                    messages.Add(ChatMessage.User(ChatInstructions.DraftInRecordLanguage(_recordLanguage)));
                                    continue;
                                }

                                stats.FallbackReason = "wrong_draft_language";
                                return await FallbackUnknownAsync(
                                    targetLanguage, toolsCalled, usageRequest, stats, cancellationToken, draftWrongLanguage: true).ConfigureAwait(false);
                            default:
                                // Budget exhaustion, model error or fidelity failure: fall back to the verified record-language draft.
                                stats.FallbackReason ??= "translation_failed";
                                return new LoopResult(
                                    draftAnswer, draftAnswer, draftSuggestions, toolsCalled, _recordLanguage, replyKind, Backed: true);
                        }
                    }

                    var translatedStatic = await _translator.TranslateStaticAsync(
                        draftAnswer, targetLanguage!, usageRequest, stats.Model, cancellationToken).ConfigureAwait(false);
                    if (translatedStatic is not null)
                    {
                        return new LoopResult(
                            translatedStatic, draftAnswer, [], toolsCalled, targetLanguage!, replyKind, Backed: true, Translated: true);
                    }

                    stats.FallbackReason ??= "translation_failed";
                    var fallbackSuggestions = replyKind == ChatReplyKind.SmallTalk ? [] : draftSuggestions;
                    return new LoopResult(
                        draftAnswer, draftAnswer, fallbackSuggestions, toolsCalled, _recordLanguage, replyKind, Backed: true);
            }

            if (round + 1 >= _options.MaxToolRounds)
            {
                stats.FallbackReason = "max_rounds";
                return await FallbackUnknownAsync(evidence.VisitorLanguage, toolsCalled, usageRequest, stats, cancellationToken).ConfigureAwait(false);
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
            var results = new List<ChatContent>(calls.Count);
            foreach (var call in calls)
            {
                toolsCalled.Add(call.Name);
                stats.ToolCalls++;
                var (result, value) = _toolbox.Execute(note.Resolve(call), note);
                evidence.Add(call, result, value);
                if (!result.IsError && call.Name != RecordToolText.SearchRecord)
                {
                    lookups.Add($"{call.Name}: {result.Result}");
                    projects.UnionWith(value is ProjectDetail opened ? [opened.Id] : AnswerSources.ListedProjects(value));
                }

                if (!result.IsError && value is not null && call.Name != RecordToolText.SearchRecord && call.Name != RecordToolText.CheckQuestion)
                {
                    quotes.Add(value);
                }

                sources.Add(value);
                results.Add(result);
            }

            // All results go back in one message, so the model keeps making parallel calls.
            messages.Add(new ChatMessage(ChatRole.User, results));
        }
    }

    /// <summary>Trial: the second look at the draft, and at copies of it that are wrong on purpose. Its own usage is kept apart.</summary>
    private async Task SecondLookAsync(
        string draft, bool accepted, bool wordProblem, EvidenceCheck evidence, bool manyProjects, IReadOnlyList<string> lookups,
        UsageRequest usageRequest, AskStats stats, CancellationToken cancellationToken)
    {
        var drafts = (_options.BreakDrafts ? SecondLook.Broken(draft, _knowledge) : []).Prepend(("real", draft)).ToList();
        stats.SecondLooks.AddRange(await Task.WhenAll(drafts.Select(d =>
        {
            var broken = EvidenceCheck.Problem.None;
            if (d.Item1 != "real")
            {
                evidence.Accepts(Normalize(d.Item2), out broken);
            }

            return SecondLook.AskAsync(
                async request => (await _model.CallAsync(usageRequest, request, 1, new ModelUse(), cancellationToken).ConfigureAwait(false))?.Reply,
                SecondLook.Request(_knowledge.Profile.Name, evidence.Question, d.Item2, lookups),
                d.Item1, d.Item2, accepted, d.Item1 == "real" ? wordProblem : broken is not null, manyProjects);
        })).ConfigureAwait(false));
    }

    private async Task<LoopResult> FallbackUnknownAsync(
        string? targetLanguage,
        IReadOnlyList<string> toolsCalled,
        UsageRequest usageRequest,
        AskStats stats,
        CancellationToken cancellationToken,
        bool draftWrongLanguage = false)
    {
        if (targetLanguage is not null && !LanguageTags.SameLanguageAndScript(targetLanguage, _recordLanguage))
        {
            var translated = await _translator.TranslateStaticAsync(
                _unknownAnswer, targetLanguage, usageRequest, stats.Model, cancellationToken).ConfigureAwait(false);
            if (translated is not null)
            {
                return new LoopResult(
                    translated, _unknownAnswer, [], toolsCalled, targetLanguage, ChatReplyKind.Unknown, Translated: true, DraftWrongLanguage: draftWrongLanguage);
            }

            stats.FallbackReason ??= "translation_failed";
        }

        return new LoopResult(
            _unknownAnswer, _unknownAnswer, [], toolsCalled, _recordLanguage, ChatReplyKind.Unknown, DraftWrongLanguage: draftWrongLanguage);
    }

    private ChatReplyKind ClassifyReply(string normalizedBody)
    {
        if (normalizedBody == _normalizedUnknown)
        {
            return ChatReplyKind.Unknown;
        }

        if (_smallTalkReplies.Contains(normalizedBody))
        {
            return ChatReplyKind.SmallTalk;
        }

        if (_faqReplies.Contains(normalizedBody))
        {
            return ChatReplyKind.Approved;
        }

        if (_declinedReplies.Contains(normalizedBody))
        {
            return ChatReplyKind.Declined;
        }

        return ChatReplyKind.Record;
    }

    private static ChatAnswer Rejected(ConversationId? id, string message) =>
        new(ChatOutcome.Rejected, id, message, []) { Language = LanguageTags.Default, ReplyKind = ChatReplyKind.Unknown };

    internal static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Decides whether a final answer is backed by the record. The engine runs the policy check on the visitor's own
    /// words, so a model that paraphrases the question can't drop a keyword. An answer is accepted when:
    /// <list type="bullet">
    /// <item>the model's check_question calls returned every candidate the visitor's own question triggers, and</item>
    /// <item>another lookup found something, or, when the check is the only evidence, the answer is one of the
    /// candidate replies word for word, and</item>
    /// <item>the answer doesn't describe a project the lookups never returned, or credit one project with
    /// another's work (<see cref="RecordWording"/>).</item>
    /// </list>
    /// The not-on-record reply itself needs only the check and a lookup, whatever the lookup found.
    /// </summary>
    private sealed class EvidenceCheck
    {
        /// <summary>What to tell the model about a draft, and how many more model calls it needs to put it right.</summary>
        public sealed record Problem(string Note, int Rounds)
        {
            public static Problem? None => null;
        }

        public string Question { get; }

        private readonly RecordToolbox _toolbox;
        private readonly RecordWording _wording;
        private readonly string _unknownAnswer;
        private readonly string _recordLanguage;
        private readonly HashSet<string> _required;
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly HashSet<string> _candidateReplies = new(StringComparer.Ordinal);
        private readonly HashSet<string> _returned = new(StringComparer.Ordinal);
        private readonly HashSet<string> _opened = new(StringComparer.Ordinal);
        private readonly HashSet<string> _listed = new(StringComparer.Ordinal);
        private bool _checked;
        private bool _lookedUp;
        private bool _found;

        /// <summary>Normalized BCP-47 language tag reported by the model on <c>check_question</c>, or null.</summary>
        public string? VisitorLanguage { get; private set; }

        /// <summary>True when at least one deterministic lookup other than <c>check_question</c> succeeded.</summary>
        public bool LookedUp => _lookedUp;

        public EvidenceCheck(RecordToolbox toolbox, RecordWording wording, string unknownAnswer, string recordLanguage, string question)
        {
            _toolbox = toolbox;
            Question = question;
            _wording = wording;
            _unknownAnswer = Normalize(unknownAnswer);
            _recordLanguage = recordLanguage;
            _required = Keys(toolbox.CheckQuestion(question)).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>Adds one lookup: what the model was sent, and the lookup's own result object (null on an error).</summary>
        public void Add(ToolCallContent call, ToolResultContent result, object? value)
        {
            // A search hint is never evidence: only a deterministic lookup backs a claim.
            if (result.IsError || call.Name == RecordToolText.SearchRecord)
            {
                return;
            }

            if (call.Name != RecordToolText.CheckQuestion)
            {
                _lookedUp = true;
                if (value is not null && RecordToolbox.FoundSomething(value))
                {
                    _found = true;
                    _returned.UnionWith(RecordWording.WordsReturned(value));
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
                if (call.Arguments.TryGetProperty("visitorLanguage", out var lang)
                    && lang.ValueKind == System.Text.Json.JsonValueKind.String
                    && LanguageTags.TryNormalizeForTranslation(lang.GetString(), out var normalizedLang)
                    && (VisitorLanguage is null || LanguageTags.SameLanguageAndScript(VisitorLanguage, _recordLanguage)))
                {
                    VisitorLanguage = normalizedLang;
                }

                var check = _toolbox.CheckQuestion(asked.GetString()!);
                _checked = true;
                _seen.UnionWith(Keys(check));
                _candidateReplies.UnionWith(check.Candidates.Select(c => Normalize(c.Reply)));

                // The replies only, not the question the result repeats: the model wrote that itself.
                foreach (var candidate in check.Candidates)
                {
                    _returned.UnionWith(RecordWording.Words(candidate.Reply));
                }
            }
        }

        /// <param name="normalizedAnswer">The answer, without its suggestions.</param>
        /// <param name="problem">What to tell the model when the wrong project is behind the answer.</param>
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
                problem = _wording.ProjectNotLookedUp(normalizedAnswer, _returned) is { } missing
                    ? new Problem(ChatInstructions.LookUpFirst(missing), Rounds: 2)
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
