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
    private static readonly TimeSpan PruneEvery = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<ConversationId, Conversation> _conversations = new();
    private long _lastPrunedTicks = DateTimeOffset.MinValue.UtcTicks;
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
        return Task.FromResult(
            _conversations.TryGetValue(id, out var conversation) && !IsExpired(conversation, _time.GetUtcNow())
                ? conversation
                : null);
    }

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, null, cancellationToken);

    public Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        Prune();
        _conversations.AddOrUpdate(
            id,
            _ => new Conversation(id, turn.At, [turn]) { Source = source },
            (_, existing) => existing with { Turns = [.. existing.Turns, turn] });
        return Task.CompletedTask;
    }

    private bool IsExpired(Conversation conversation, DateTimeOffset now) => conversation.StartedAt < now - _retention;

    /// <summary>Drops expired conversations, at most once a minute, so reads and writes stay cheap.</summary>
    private void Prune()
    {
        var now = _time.GetUtcNow();
        var last = Interlocked.Read(ref _lastPrunedTicks);
        if (now.UtcTicks - last < PruneEvery.Ticks
            || Interlocked.CompareExchange(ref _lastPrunedTicks, now.UtcTicks, last) != last)
        {
            return;
        }

        foreach (var (key, conversation) in _conversations)
        {
            if (IsExpired(conversation, now))
            {
                _conversations.TryRemove(key, out _);
            }
        }
    }
}
