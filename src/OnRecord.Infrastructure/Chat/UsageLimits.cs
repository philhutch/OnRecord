namespace OnRecord.Infrastructure.Chat;

/// <summary>Limits for every <c>IUsageGuard</c> adapter (in memory, SQLite, Azure Table Storage).</summary>
public sealed class UsageLimits
{
    /// <summary>Most questions one client may ask per hour.</summary>
    public int QuestionsPerClientPerHour { get; set; } = 30;

    /// <summary>Most model tokens (input plus output) for the whole site per UTC day. 0 means no daily cap.</summary>
    public long DailyTokenBudget { get; set; } = 1_000_000;

    /// <summary>
    /// How long an unsettled reservation stays open in a shared store. A reservation is normally settled within
    /// seconds; one whose server stopped mid-call is then charged in full (the provider may have billed it), and a
    /// late settlement corrects the charge to real usage. Keep it longer than the slowest model call.
    /// </summary>
    public int ReservationTimeoutMinutes { get; set; } = 10;

    /// <summary>Throws when a limit is out of range, so a bad setting stops the server at startup.</summary>
    public void Validate()
    {
        if (QuestionsPerClientPerHour < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(QuestionsPerClientPerHour), "Chat:Limits:QuestionsPerClientPerHour must be at least 1.");
        }

        if (DailyTokenBudget < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(DailyTokenBudget), "Chat:Limits:DailyTokenBudget can't be negative (0 means no cap).");
        }

        if (ReservationTimeoutMinutes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ReservationTimeoutMinutes), "Chat:Limits:ReservationTimeoutMinutes must be at least 1.");
        }
    }
}
