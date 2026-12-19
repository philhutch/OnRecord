using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>
/// A record of each chat under a random id: the question and answer text (with emails and phone numbers masked)
/// and the tools called. No address or client key is stored, but the text can still identify a visitor who
/// typed, for example, their name. A conversation may also carry one approved <see cref="SourceTag"/> saying where it
/// started; nothing else about the visit is kept.
/// Implementations drop conversations once their retention period has passed.
/// </summary>
public interface IConversationLog
{
    /// <summary>The conversation, or null when it is unknown or has expired.</summary>
    Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default);

    Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a turn with the conversation's link source tag. <paramref name="source"/> is kept only when this turn starts
    /// the conversation; on a later turn it is ignored, so a conversation's source never changes. The built-in stores
    /// keep it; a store written before source tags existed inherits this default, which drops the tag and logs the turn.
    /// </summary>
    Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, cancellationToken);
}
