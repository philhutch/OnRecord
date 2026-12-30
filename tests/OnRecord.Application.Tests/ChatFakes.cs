using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Application.Tests;

/// <summary>A model that plays back replies in order and remembers every request.</summary>
internal sealed class ScriptedModel(params ChatModelReply[] replies) : IChatModel
{
    private readonly Queue<ChatModelReply> _replies = new(replies);

    public List<ChatRequest> Requests { get; } = [];

    public int MaxOutputTokens => 100;

    /// <summary>When set, the call with this index (from 0) waits for it before replying.</summary>
    public (int Call, TaskCompletionSource Release)? Hold { get; set; }

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        // Copy the messages: the use case keeps adding to its list.
        Requests.Add(request with { Messages = [.. request.Messages] });
        if (Hold is { } hold && Requests.Count - 1 == hold.Call)
        {
            await hold.Release.Task;
        }

        return _replies.Dequeue();
    }

    /// <summary>One model reply that calls several tools at once.</summary>
    public static ChatModelReply Calls(params (string Id, string Tool, object Arguments)[] calls) =>
        new(calls.Select(c => (ChatContent)new ToolCallContent(c.Id, c.Tool, JsonSerializer.SerializeToElement(c.Arguments))).ToList(),
            ChatStopReason.ToolCalls, new ChatUsage(100, 10));

    /// <summary>check_question plus one lookup, the usual first round.</summary>
    public static ChatModelReply CheckAnd(string question, string tool, object arguments) =>
        Calls(("check", "check_question", new { question }), ("lookup", tool, arguments));

    public static ChatModelReply Say(string text) =>
        new([new TextContent(text)], ChatStopReason.Finished, new ChatUsage(100, 20));

    public static ChatModelReply Call(string id, string tool, object arguments) =>
        new([new ToolCallContent(id, tool, JsonSerializer.SerializeToElement(arguments))], ChatStopReason.ToolCalls, new ChatUsage(100, 10));
}

internal sealed class FakeGuard : IUsageGuard
{
    public bool Allow { get; set; } = true;

    /// <summary>How many model calls the budget allows; null for no limit.</summary>
    public int? CallsAllowed { get; set; }

    public List<long> Reservations { get; } = [];

    public ChatUsage Recorded { get; private set; } = ChatUsage.None;

    public int SettleCalls { get; private set; }

    /// <summary>What was counted against a limit, or refused.</summary>
    public List<UsageRequest> Checked { get; } = [];

    public Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        Checked.Add(request);
        return Task.FromResult(Allow ? UsageDecision.Allow : UsageDecision.Deny("No."));
    }

    public Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        if (CallsAllowed is { } allowed && Reservations.Count >= allowed)
        {
            return Task.FromResult<UsageReservation?>(null);
        }

        Reservations.Add(tokens);
        return Task.FromResult<UsageReservation?>(new UsageReservation(request, tokens, new DateOnly(2026, 1, 1)));
    }

    public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        Recorded += actual;
        SettleCalls++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeLog : IConversationLog
{
    public Dictionary<ConversationId, Conversation> Conversations { get; } = [];

    public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Conversations.GetValueOrDefault(id));

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, null, cancellationToken);

    public Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default)
    {
        Conversations[id] = Conversations.TryGetValue(id, out var c)
            ? c with { Turns = [.. c.Turns, turn] }
            : new Conversation(id, turn.At, [turn]) { Source = source };
        return Task.CompletedTask;
    }
}
