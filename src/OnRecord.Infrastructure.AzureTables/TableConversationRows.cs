using System.Text.Json;
using Azure.Data.Tables;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>Turns stored rows into conversations, for both the log and the reader, so they can't drift apart.</summary>
internal static class TableConversationRows
{
    /// <summary>Row keys are zero-padded turn numbers, and the service returns them in order; sort anyway to be safe.</summary>
    public static void Sort(List<TableEntity> rows) => rows.Sort((a, b) => string.CompareOrdinal(a.RowKey, b.RowKey));

    /// <param name="rows">Every row of one conversation, in order. At least one.</param>
    public static Conversation Conversation(ConversationId id, IReadOnlyList<TableEntity> rows) =>
        new(id, rows[0].GetDateTimeOffset("StartedAt") ?? rows[0].GetDateTimeOffset("At")!.Value, rows.Select(Turn).ToList())
        {
            Source = SourceTag.TryParse(rows[0].GetString("Source"), out var source) ? source : null,
        };

    private static ConversationTurn Turn(TableEntity row) => new(
        row.GetDateTimeOffset("At")!.Value,
        row.GetString("Question") ?? "",
        row.GetString("Answer") ?? "",
        JsonSerializer.Deserialize<List<string>>(row.GetString("Tools") ?? "[]") ?? [])
    {
        HistoryNote = row.GetString("HistoryNote"),
        ReplyKind = StoredReplyKind.Read(row.GetString("ReplyKind")),
    };
}
