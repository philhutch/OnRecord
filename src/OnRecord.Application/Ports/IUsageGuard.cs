using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>What a visitor sent. Each kind has an hourly limit of its own.</summary>
public enum UsageKind
{
    /// <summary>A question for the chat, which takes the chat model.</summary>
    Question,

    /// <summary>A job posting to match, which works without the chat model. Its calls leave the last quarter of the daily budget for the chat.</summary>
    Posting,
}

/// <summary>
/// Who is asking, for limits only. <see cref="ClientKey"/> is an opaque key the host derives (for example a
/// salted hash of the caller's address); it is never written to the conversation log.
/// </summary>
public sealed record UsageRequest(string ClientKey, ConversationId ConversationId)
{
    public UsageKind Kind { get; init; }
}

public sealed record UsageDecision(bool Allowed, string? Reason)
{
    public static UsageDecision Allow { get; } = new(true, null);

    public static UsageDecision Deny(string reason) => new(false, reason);
}

/// <summary>
/// Tokens held against the shared budget for one model call, until the call's real usage is known. <see cref="Id"/>
/// lets a shared store find the reservation again when it is settled.
/// </summary>
public sealed record UsageReservation(UsageRequest Request, long Tokens, DateOnly Day)
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
}

/// <summary>
/// Keeps spending and abuse in check. Each question or posting is admitted once (per-client limits), and every model call
/// first reserves tokens against the shared budget, then settles the reservation with what the call really used.
/// Reserving before each call is what makes the budget a hard cap, also across concurrent questions.
/// </summary>
public interface IUsageGuard
{
    /// <summary>
    /// Counts one question or posting against the caller's limits. A spent token budget turns away a question, but not a posting,
    /// because the matching words cost no tokens.
    /// </summary>
    Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Holds <paramref name="tokens"/> for one model call, or returns null when the budget can't cover it. For a posting, that is also when it
    /// would leave less than the chat's quarter. Checking and holding are one step, so calls at the same time can't count on the same room.
    /// </summary>
    Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default);

    /// <summary>Replaces a reservation with the call's real usage.</summary>
    Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default);
}
