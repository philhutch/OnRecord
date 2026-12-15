using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Evaluation;

/// <summary>
/// A token budget for one eval run: every question is admitted, and model calls stop once the run's settled usage
/// plus its open reservations would pass <see cref="Budget"/>. Unlike the chat API's daily budget it never resets,
/// so a run that crosses midnight UTC can't spend the budget twice.
/// </summary>
public sealed class RunTokenBudget : IUsageGuard
{
    private readonly Lock _gate = new();
    private long _settled;
    private long _outstanding;

    public RunTokenBudget(long budget)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(budget, 1);
        Budget = budget;
    }

    public long Budget { get; }

    /// <summary>Tokens the run's settled calls have used.</summary>
    public long Spent
    {
        get
        {
            lock (_gate)
            {
                return _settled;
            }
        }
    }

    public Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(UsageDecision.Allow);

    public Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        lock (_gate)
        {
            if (_settled + _outstanding + tokens > Budget)
            {
                return Task.FromResult<UsageReservation?>(null);
            }

            _outstanding += tokens;
        }

        return Task.FromResult<UsageReservation?>(new UsageReservation(request, tokens, default));
    }

    public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(actual);
        lock (_gate)
        {
            _outstanding = Math.Max(0, _outstanding - reservation.Tokens);
            _settled += actual.Total;
        }

        return Task.CompletedTask;
    }
}
