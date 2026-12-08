using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>
/// A record of each chat under a random id: the question and answer text (with emails and phone numbers masked)
/// and the tools called. No address or client key is stored, but the text can still identify a visitor who
/// typed, for example, their name.
/// Implementations drop conversations once their retention period has passed.
/// </summary>
public interface IConversationLog
{
    /// <summary>The conversation, or null when it is unknown or has expired.</summary>
    Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default);

    Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default);
}
