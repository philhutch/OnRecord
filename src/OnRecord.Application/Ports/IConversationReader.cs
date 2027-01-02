using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>
/// Lists the conversations in the log, for their owner to read. Separate from <see cref="IConversationLog"/>, so the
/// public chat has no way to list them, and a host that only reads needs no write access: implementations never create
/// or change anything in the store.
/// </summary>
public interface IConversationReader
{
    /// <summary>
    /// The conversations that started at or after <paramref name="startedSince"/>, newest first. Empty when the store
    /// doesn't exist yet. A store that refuses access throws, so that never looks like an empty log.
    /// </summary>
    Task<IReadOnlyList<Conversation>> ListAsync(DateTimeOffset startedSince, CancellationToken cancellationToken = default);
}
