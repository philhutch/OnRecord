using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>
/// Who is asking, for limits only. <see cref="ClientKey"/> is an opaque key the host derives (for example a
/// salted hash of the caller's address); it is never written to the conversation log.
/// </summary>
public sealed record UsageRequest(string ClientKey, ConversationId ConversationId);

public sealed record UsageDecision(bool Allowed, string? Reason)
{
    public static UsageDecision Allow { get; } = new(true, null);

    public static UsageDecision Deny(string reason) => new(false, reason);
}

/// <summary>Keeps spending and abuse in check. Asked before each question, told what each question cost.</summary>
public interface IUsageGuard
{
    Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default);

    Task RecordAsync(UsageRequest request, ChatUsage usage, CancellationToken cancellationToken = default);
}
