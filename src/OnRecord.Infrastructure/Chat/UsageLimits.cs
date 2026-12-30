using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Chat;

/// <summary>Limits for every <c>IUsageGuard</c> adapter (in memory, SQLite, Azure Table Storage).</summary>
public sealed class UsageLimits
{
    /// <summary>Most questions one client may ask per hour.</summary>
    public int QuestionsPerClientPerHour { get; set; } = 30;

    /// <summary>Most job postings one client may match per hour, counted apart from questions.</summary>
    public int PostingsPerClientPerHour { get; set; } = 20;

    /// <summary>
    /// Most model tokens (input plus output) for the whole site per UTC day. 0 means no daily cap. Job postings can't use the last quarter
    /// of it, so that many of them never leave the chat without any.
    /// </summary>
    public long DailyTokenBudget { get; set; } = 1_000_000;

    /// <summary>
    /// How long an unsettled reservation stays open in a shared store. A reservation is normally settled within
    /// seconds; one whose server stopped mid-call is then charged in full (the provider may have billed it), and a
    /// late settlement corrects the charge to real usage. Keep it longer than the slowest model call.
    /// </summary>
    public int ReservationTimeoutMinutes { get; set; } = 10;

    /// <summary>The hourly limit for one kind of request.</summary>
    public int PerClientPerHour(UsageKind kind) => kind == UsageKind.Posting ? PostingsPerClientPerHour : QuestionsPerClientPerHour;

    /// <summary>
    /// How much of the daily budget can be in use after a call for one kind of request, 0 for no cap. A posting leaves the last quarter for
    /// the chat, whoever used the rest.
    /// </summary>
    public long DailyTokenBudgetFor(UsageKind kind) => kind == UsageKind.Posting ? DailyTokenBudget - (DailyTokenBudget / 4) : DailyTokenBudget;

    /// <summary>
    /// The key a store counts a request under, so that a client's postings and questions each have a count of their own. A question's is
    /// the client key itself, as it was before postings existed.
    /// </summary>
    public static string CountedUnder(UsageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Kind == UsageKind.Posting ? $"posting-{request.ClientKey}" : request.ClientKey;
    }

    /// <summary>The refusal when a client is over its hourly limit.</summary>
    public static UsageDecision TooMany(UsageKind kind) =>
        UsageDecision.Deny(kind == UsageKind.Posting ? "Too many postings this hour." : "Too many questions this hour.");

    /// <summary>Throws when a limit is out of range, so a bad setting stops the server at startup.</summary>
    public void Validate()
    {
        if (QuestionsPerClientPerHour < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(QuestionsPerClientPerHour), "Chat:Limits:QuestionsPerClientPerHour must be at least 1.");
        }

        if (PostingsPerClientPerHour < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(PostingsPerClientPerHour), "Chat:Limits:PostingsPerClientPerHour must be at least 1.");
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
