using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// Per-client hourly question limits and a site-wide daily token budget, kept in memory. Fits one server
/// process; a host that scales out needs a shared store instead.
/// </summary>
public sealed class InMemoryUsageGuard : IUsageGuard
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly UsageLimits _limits;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _questions = new(StringComparer.Ordinal);
    private DateOnly _day;
    private long _tokensToday;

    public InMemoryUsageGuard(UsageLimits limits, TimeProvider? time = null)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        _time = time ?? TimeProvider.System;
    }

    public Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            RollDay(now);
            if (_limits.DailyTokenBudget > 0 && _tokensToday >= _limits.DailyTokenBudget)
            {
                return Task.FromResult(UsageDecision.Deny("The daily budget is used up."));
            }

            if (!_questions.TryGetValue(request.ClientKey, out var asked))
            {
                asked = new Queue<DateTimeOffset>();
                _questions[request.ClientKey] = asked;
            }

            while (asked.Count > 0 && now - asked.Peek() >= Window)
            {
                asked.Dequeue();
            }

            if (asked.Count >= _limits.QuestionsPerClientPerHour)
            {
                return Task.FromResult(UsageDecision.Deny("Too many questions this hour."));
            }

            asked.Enqueue(now);
            PruneIdleClients(now);
            return Task.FromResult(UsageDecision.Allow);
        }
    }

    public Task RecordAsync(UsageRequest request, ChatUsage usage, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (_gate)
        {
            RollDay(_time.GetUtcNow());
            _tokensToday += usage.Total;
        }

        return Task.CompletedTask;
    }

    private void RollDay(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today != _day)
        {
            _day = today;
            _tokensToday = 0;
        }
    }

    private void PruneIdleClients(DateTimeOffset now)
    {
        if (_questions.Count < 10_000)
        {
            return;
        }

        foreach (var key in _questions.Where(p => p.Value.Count == 0 || now - p.Value.Last() >= Window).Select(p => p.Key).ToList())
        {
            _questions.Remove(key);
        }
    }
}
