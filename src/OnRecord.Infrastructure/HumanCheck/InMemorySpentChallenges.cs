using System.Collections.Concurrent;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.HumanCheck;

/// <summary>Used challenges kept in memory until they expire. Fits one process; lost on restart.</summary>
public sealed class InMemorySpentChallenges(TimeProvider? time = null) : ISpentChallenges
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _spent = new(StringComparer.Ordinal);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _lastPrunedTicks;

    public Task<bool> TrySpendAsync(string challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(challenge);
        Prune();
        return Task.FromResult(_spent.TryAdd(challenge, expiresAt));
    }

    private void Prune()
    {
        var now = _time.GetUtcNow();
        var forgetBefore = now - HumanCheckOptions.KeepSpentAfterExpiry;
        var last = Interlocked.Read(ref _lastPrunedTicks);
        if (now.UtcTicks - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref _lastPrunedTicks, now.UtcTicks, last) != last)
        {
            return;
        }

        foreach (var (key, expiresAt) in _spent)
        {
            if (expiresAt <= forgetBefore)
            {
                _spent.TryRemove(key, out _);
            }
        }
    }
}
