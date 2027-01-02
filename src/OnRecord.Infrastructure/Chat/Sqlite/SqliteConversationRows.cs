using System.Text.Json;
using Microsoft.Data.Sqlite;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>Turns stored rows into conversations, for both the log and the reader, so they can't drift apart.</summary>
internal static class SqliteConversationRows
{
    /// <summary>The columns of <c>conversation_turns</c> that <see cref="Turn"/> reads, in its order.</summary>
    public static readonly IReadOnlyList<string> TurnColumns = ["at", "question", "answer", "tools", "history_note", "reply_kind"];

    /// <param name="first">Where the first of <see cref="TurnColumns"/> is in the row.</param>
    public static ConversationTurn Turn(SqliteDataReader row, int first) => new(
        new DateTimeOffset(row.GetInt64(first), TimeSpan.Zero),
        row.GetString(first + 1),
        row.GetString(first + 2),
        JsonSerializer.Deserialize<List<string>>(row.GetString(first + 3)) ?? [])
    {
        HistoryNote = Text(row, first + 4),
        ReplyKind = StoredReplyKind.Read(Text(row, first + 5)),
    };

    public static SourceTag? Source(SqliteDataReader row, int column) =>
        SourceTag.TryParse(Text(row, column), out var tag) ? tag : null;

    private static string? Text(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);
}
