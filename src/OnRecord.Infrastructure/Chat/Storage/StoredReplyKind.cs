using OnRecord.Application.Chat;

namespace OnRecord.Infrastructure.Chat.Storage;

/// <summary>How the durable stores write <see cref="ConversationTurn.ReplyKind"/>: by name.</summary>
public static class StoredReplyKind
{
    public static string? Write(ChatReplyKind? kind) => kind?.ToString();

    /// <summary>The kind, or null for a turn without one or with a name that this version doesn't know.</summary>
    public static ChatReplyKind? Read(string? name) =>
        Enum.GetValues<ChatReplyKind>().Cast<ChatReplyKind?>().FirstOrDefault(k => k.ToString() == name);
}
