using System.Collections.Concurrent;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// Keeps conversations in memory and forgets each one once <c>retention</c> has passed since it started. For tests
/// and local runs: everything is lost when the process stops.
/// </summary>
public sealed class InMemoryConversationLog : IConversationLog
{
    private readonly ConcurrentDictionary<ConversationId, Conversation> _conversations = new();
    private readonly TimeSpan _retention;
    private readonly TimeProvider _time;

    public InMemoryConversationLog(TimeSpan retention, TimeProvider? time = null)
    {
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), "Retention must be positive.");
        }

        _retention = retention;
        _time = time ?? TimeProvider.System;
    }

    public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default)
    {
        Prune();
        return Task.FromResult(_conversations.TryGetValue(id, out var conversation) ? conversation : null);
    }

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        Prune();
        _conversations.AddOrUpdate(
            id,
            _ => new Conversation(id, turn.At, [turn]),
            (_, existing) => existing with { Turns = [.. existing.Turns, turn] });
        return Task.CompletedTask;
    }

    private void Prune()
    {
        var cutoff = _time.GetUtcNow() - _retention;
        foreach (var (key, conversation) in _conversations)
        {
            if (conversation.StartedAt < cutoff)
            {
                _conversations.TryRemove(key, out _);
            }
        }
    }
}
