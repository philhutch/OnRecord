using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// Per-client hourly question limits and a site-wide daily token budget, kept in memory. The budget counts
/// settled usage plus every open reservation, so concurrent calls can't overspend it. Fits one server process;
/// a host that scales out needs a shared store instead.
/// </summary>
public sealed class InMemoryUsageGuard : IUsageGuard
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromMinutes(1);

    private readonly UsageLimits _limits;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _questions = new(StringComparer.Ordinal);
    private DateOnly _day;
    private long _tokensToday;
    private DateTimeOffset _lastPruned = DateTimeOffset.MinValue;

    public InMemoryUsageGuard(UsageLimits limits, TimeProvider? time = null)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        if (limits.QuestionsPerClientPerHour < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "Chat:Limits:QuestionsPerClientPerHour must be at least 1.");
        }

        if (limits.DailyTokenBudget < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "Chat:Limits:DailyTokenBudget can't be negative (0 means no cap).");
        }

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

    public Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        lock (_gate)
        {
            RollDay(_time.GetUtcNow());
            if (_limits.DailyTokenBudget > 0 && _tokensToday + tokens > _limits.DailyTokenBudget)
            {
                return Task.FromResult<UsageReservation?>(null);
            }

            _tokensToday += tokens;
            return Task.FromResult<UsageReservation?>(new UsageReservation(request, tokens, _day));
        }
    }

    public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(actual);
        lock (_gate)
        {
            RollDay(_time.GetUtcNow());

            // A reservation from before midnight was cleared with the old day; charge the real usage to today.
            _tokensToday += reservation.Day == _day ? actual.Total - reservation.Tokens : actual.Total;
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
        // At most once a minute, and only once there are many clients, so a request never pays for a full scan.
        if (_questions.Count < 10_000 || now - _lastPruned < PruneEvery)
        {
            return;
        }

        _lastPruned = now;
        foreach (var key in _questions.Where(p => p.Value.Count == 0 || now - p.Value.Last() >= Window).Select(p => p.Key).ToList())
        {
            _questions.Remove(key);
        }
    }
}
