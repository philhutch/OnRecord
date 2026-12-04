using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Application.Tests;

/// <summary>A model that plays back replies in order and remembers every request.</summary>
internal sealed class ScriptedModel(params ChatModelReply[] replies) : IChatModel
{
    private readonly Queue<ChatModelReply> _replies = new(replies);

    public List<ChatRequest> Requests { get; } = [];

    public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        // Copy the messages: the use case keeps adding to its list.
        Requests.Add(request with { Messages = [.. request.Messages] });
        return Task.FromResult(_replies.Dequeue());
    }

    public static ChatModelReply Say(string text) =>
        new([new TextContent(text)], ChatStopReason.Finished, new ChatUsage(100, 20));

    public static ChatModelReply Call(string id, string tool, object arguments) =>
        new([new ToolCallContent(id, tool, JsonSerializer.SerializeToElement(arguments))], ChatStopReason.ToolCalls, new ChatUsage(100, 10));
}

internal sealed class FakeGuard : IUsageGuard
{
    public bool Allow { get; set; } = true;

    public ChatUsage Recorded { get; private set; } = ChatUsage.None;

    public int RecordCalls { get; private set; }

    public Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Allow ? UsageDecision.Allow : UsageDecision.Deny("No."));

    public Task RecordAsync(UsageRequest request, ChatUsage usage, CancellationToken cancellationToken = default)
    {
        Recorded += usage;
        RecordCalls++;
        return Task.CompletedTask;
    }
}

internal sealed class FakeLog : IConversationLog
{
    public Dictionary<ConversationId, Conversation> Conversations { get; } = [];

    public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Conversations.GetValueOrDefault(id));

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default)
    {
        Conversations[id] = Conversations.TryGetValue(id, out var c)
            ? c with { Turns = [.. c.Turns, turn] }
            : new Conversation(id, turn.At, [turn]);
        return Task.CompletedTask;
    }
}
