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

        var toolsCalled = new List<string>();
        var usage = ChatUsage.None;
        string reply;
        try
        {
            reply = await RunToolLoopAsync(messages, toolsCalled, u => usage += u, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Spend counts even when the model call fails part-way.
            if (usage.Total > 0)
            {
                await _usageGuard.RecordAsync(usageRequest, usage, CancellationToken.None).ConfigureAwait(false);
            }
        }

        var (answer, suggestions) = ChatInstructions.SplitSuggestions(reply, _options.MaxSuggestions);
        if (answer.Length == 0)
        {
            answer = _unknownAnswer;
        }

        await _log.AppendAsync(id, new ConversationTurn(_time.GetUtcNow(), text, answer, toolsCalled), cancellationToken)
            .ConfigureAwait(false);
        return new ChatAnswer(ChatOutcome.Answered, id, answer, suggestions);
    }

    private async Task<string> RunToolLoopAsync(
        List<ChatMessage> messages, List<string> toolsCalled, Action<ChatUsage> addUsage, CancellationToken cancellationToken)
    {
        for (var round = 0; ; round++)
        {
            var reply = await _model.CompleteAsync(new ChatRequest(_instructions, messages, _toolbox.Tools), cancellationToken)
                .ConfigureAwait(false);
            addUsage(reply.Usage);

            var calls = reply.ToolCalls.ToList();
            switch (reply.StopReason)
            {
                case ChatStopReason.Refused:
                    return _unknownAnswer;
                case ChatStopReason.ToolCalls when calls.Count > 0:
                    break;
                default:
                    // Finished, or cut off: use whatever text there is.
                    return reply.Text;
            }

            if (round + 1 >= _options.MaxToolRounds)
            {
                return _unknownAnswer;
            }

            messages.Add(new ChatMessage(ChatRole.Assistant, reply.Content));
            var results = new List<ChatContent>(calls.Count);
            foreach (var call in calls)
            {
                toolsCalled.Add(call.Name);
                results.Add(_toolbox.Run(call));
            }

            // All results go back in one message, so the model keeps making parallel calls.
            messages.Add(new ChatMessage(ChatRole.User, results));
        }
    }

    private static ChatAnswer Rejected(ConversationId? id, string message) => new(ChatOutcome.Rejected, id, message, []);
}
