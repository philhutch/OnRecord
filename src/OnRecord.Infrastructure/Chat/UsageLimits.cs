namespace OnRecord.Infrastructure.Chat;

/// <summary>Limits for <see cref="InMemoryUsageGuard"/>.</summary>
public sealed class UsageLimits
{
    /// <summary>Most questions one client may ask per hour.</summary>
    public int QuestionsPerClientPerHour { get; set; } = 30;

    /// <summary>Most model tokens (input plus output) for the whole site per UTC day. 0 means no daily cap.</summary>
    public long DailyTokenBudget { get; set; } = 1_000_000;
}
