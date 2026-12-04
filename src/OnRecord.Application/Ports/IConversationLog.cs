using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>
/// An anonymous record of each chat: the questions, the answers and the tools called, under a random id.
/// Implementations drop conversations once their retention period has passed.
/// </summary>
public interface IConversationLog
{
    /// <summary>The conversation, or null when it is unknown or has expired.</summary>
    Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default);

    Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default);
}
