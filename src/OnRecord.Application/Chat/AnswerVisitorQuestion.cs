using OnRecord.Application.Ports;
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
}

/// <summary>A visitor's question. <see cref="ConversationId"/> is null for the first question of a chat.</summary>
public sealed record VisitorQuestion(string Text, ConversationId? ConversationId, string ClientKey);

public sealed record ChatAnswer(
    ChatOutcome Outcome,
    ConversationId? ConversationId,
    string Answer,
    IReadOnlyList<string> Suggestions);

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
    private readonly string _instructions;
    private readonly string _unknownAnswer;
    private readonly HashSet<string> _approvedReplies;
    private readonly SemaphoreSlim[] _gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public AnswerVisitorQuestion(
        IChatModel model,
        RecordToolbox toolbox,
        IUsageGuard usageGuard,
        IConversationLog log,
        KnowledgeBase knowledge,
        ChatOptions options,
        TimeProvider? time = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _toolbox = toolbox ?? throw new ArgumentNullException(nameof(toolbox));
        _usageGuard = usageGuard ?? throw new ArgumentNullException(nameof(usageGuard));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        ArgumentNullException.ThrowIfNull(knowledge);
        _options = options ?? throw new ArgumentNullException(nameof(options));
        options.Validate();
        _time = time ?? TimeProvider.System;
        _instructions = ChatInstructions.For(knowledge, options.ExtraInstructions, options.MaxSuggestions);
        _unknownAnswer = knowledge.Policy.UnknownAnswer;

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
        var text = question.Text?.Trim() ?? "";
        if (text.Length == 0)
        {
            return Rejected(question.ConversationId, "Please type a question.");
        }

        if (text.Length > _options.MaxQuestionLength)
        {
            return Rejected(question.ConversationId, $"Please keep questions under {_options.MaxQuestionLength} characters.");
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
            return await AskSerializedAsync(question, text, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate?.Release();
        }
    }

    private async Task<ChatAnswer> AskSerializedAsync(VisitorQuestion question, string text, CancellationToken cancellationToken)
    {
        // An unknown or expired id starts a fresh conversation rather than failing.
        var conversation = question.ConversationId is { } existing
            ? await _log.GetAsync(existing, cancellationToken).ConfigureAwait(false)
            : null;
        var id = conversation?.Id ?? ConversationId.New();
        var history = conversation?.Turns ?? [];

        if (history.Count >= _options.MaxTurnsPerConversation)
        {
            return new ChatAnswer(ChatOutcome.LimitReached, id, _options.LimitReachedAnswer, []);
        }

        var usageRequest = new UsageRequest(question.ClientKey, id);
        var decision = await _usageGuard.CheckAsync(usageRequest, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed)
        {
            // Hand back only an id that is already in the log.
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, []);
        }

        var messages = new List<ChatMessage>();
        foreach (var turn in history.TakeLast(Math.Max(0, _options.HistoryTurns)))
        {
            messages.Add(ChatMessage.User(turn.Question));
            messages.Add(ChatMessage.Assistant(turn.Answer));
        }

        messages.Add(ChatMessage.User(text));

        var loop = await RunToolLoopAsync(usageRequest, messages, cancellationToken).ConfigureAwait(false);
        if (loop.BudgetSpent)
        {
            return new ChatAnswer(ChatOutcome.LimitReached, conversation?.Id, _options.LimitReachedAnswer, []);
        }

        var (answer, suggestions) = ChatInstructions.SplitSuggestions(loop.Text, _options.MaxSuggestions);
        if (answer.Length == 0)
        {
            (answer, suggestions) = (_unknownAnswer, []);
        }

        var turnToLog = new ConversationTurn(
            _time.GetUtcNow(), TranscriptRedactor.Redact(text), TranscriptRedactor.Redact(answer), loop.ToolsCalled);
        await _log.AppendAsync(id, turnToLog, cancellationToken).ConfigureAwait(false);
        return new ChatAnswer(ChatOutcome.Answered, id, answer, suggestions);
    }

    private sealed record LoopResult(string Text, IReadOnlyList<string> ToolsCalled, bool BudgetSpent = false);

    private async Task<LoopResult> RunToolLoopAsync(UsageRequest usageRequest, List<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var toolsCalled = new List<string>();
        var evidence = new EvidenceCheck();
        for (var round = 0; ; round++)
        {
            var request = new ChatRequest(_instructions, messages, _toolbox.Tools);
            var reply = await CallModelAsync(usageRequest, request, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                return new LoopResult("", toolsCalled, BudgetSpent: true);
            }

            var calls = reply.ToolCalls.ToList();
            switch (reply.StopReason)
            {
                case ChatStopReason.Refused:
                    return new LoopResult(_unknownAnswer, toolsCalled);
                case ChatStopReason.TooLong:
                    // A cut-off answer (or a cut-off tool call) is never shown or logged as if it were complete.
                    return new LoopResult(_options.TooLongAnswer, toolsCalled);
                case ChatStopReason.ToolCalls when calls.Count > 0:
                    break;
                default:
                    // Only an answer backed by the record goes to the visitor; otherwise the policy's fallback.
                    return new LoopResult(evidence.Satisfied || IsApprovedReply(reply.Text) ? reply.Text : _unknownAnswer, toolsCalled);
            }

            if (round + 1 >= _options.MaxToolRounds)
            {
                return new LoopResult(_unknownAnswer, toolsCalled);
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
            var results = new List<ChatContent>(calls.Count);
            foreach (var call in calls)
            {
                toolsCalled.Add(call.Name);
                var result = _toolbox.Run(call);
                evidence.Add(call, result);
                results.Add(result);
            }

            // All results go back in one message, so the model keeps making parallel calls.
            messages.Add(new ChatMessage(ChatRole.User, results));
        }
    }

    /// <summary>Reserves budget for one model call, makes it and settles the reservation. Null when the budget is spent.</summary>
    private async Task<ChatModelReply?> CallModelAsync(UsageRequest usageRequest, ChatRequest request, CancellationToken cancellationToken)
    {
        var reservation = await _usageGuard.ReserveAsync(usageRequest, EstimateTokens(request), cancellationToken).ConfigureAwait(false);
        if (reservation is null)
        {
            return null;
        }

        // If the call throws, the reservation is left in place: the provider may have billed part of it.
        var reply = await _model.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
        await _usageGuard.SettleAsync(reservation, reply.Usage, CancellationToken.None).ConfigureAwait(false);
        return reply;
    }

    /// <summary>
    /// A generous estimate of one call's tokens: about three characters per input token (real text runs closer to
    /// four) plus the model's full output allowance.
    /// </summary>
    private long EstimateTokens(ChatRequest request)
    {
        long chars = request.Instructions.Length;
        foreach (var tool in request.Tools)
        {
            chars += tool.Name.Length + tool.Description.Length + tool.InputSchema.GetRawText().Length;
        }

        foreach (var message in request.Messages)
        {
            foreach (var content in message.Content)
            {
                chars += content switch
                {
                    TextContent t => t.Text.Length,
                    ToolCallContent c => c.Name.Length + c.Arguments.GetRawText().Length,
                    ToolResultContent r => r.Result.Length,
                    ProviderContent p => p.Data.Length,
                    _ => 0,
                };
            }
        }

        return (chars + 2) / 3 + _model.MaxOutputTokens;
    }

    private bool IsApprovedReply(string text) =>
        _approvedReplies.Contains(Normalize(ChatInstructions.SplitSuggestions(text, 0).Answer));

    private static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private SemaphoreSlim GateFor(ConversationId id) =>
        _gates[(int)((uint)StringComparer.Ordinal.GetHashCode(id.Value) % (uint)_gates.Length)];

    private static ChatAnswer Rejected(ConversationId? id, string message) => new(ChatOutcome.Rejected, id, message, []);

    /// <summary>
    /// Tracks whether this question's answer is backed by the record: check_question must have run, and either it
    /// returned a candidate (an approved answer or a declined topic) or another lookup succeeded.
    /// </summary>
    private sealed class EvidenceCheck
    {
        private bool _checked;
        private bool _found;

        public bool Satisfied => _checked && _found;

        public void Add(ToolCallContent call, ToolResultContent result)
        {
            if (result.IsError)
            {
                return;
            }

            if (call.Name == RecordToolText.CheckQuestion)
            {
                _checked = true;
                _found |= HasCandidates(result.Result);
            }
            else
            {
                _found = true;
            }
        }

        private static bool HasCandidates(string json)
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("candidates", out var candidates)
                && candidates.ValueKind == System.Text.Json.JsonValueKind.Array
                && candidates.GetArrayLength() > 0;
        }
    }
}
