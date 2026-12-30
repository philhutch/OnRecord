using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>
/// The conversation log in Azure Table Storage: one partition per conversation, one entity per turn, with the turn
/// number as the row key. Two instances that append to the same conversation at once can't both write the same turn
/// number, so the later one reads again and takes the next. Table Storage has no automatic expiry, so conversations
/// past retention are hidden on read and deleted by <see cref="PurgeExpiredAsync"/>, which the host runs on a timer
/// or as a scheduled job. The first turn's entity (row key <c>000001</c>) also holds the conversation's
/// <c>Source</c> tag, when it has one, so chats can be counted by source with one query on that row key.
/// </summary>
public sealed class TableConversationLog : IConversationLog, IStoreMaintenance
{
    /// <summary>Table Storage holds at most 32K characters in one text property; longer text is cut to this.</summary>
    internal const int MaxTextLength = 30_000;

    private readonly AzureTablesStore _store;
    private readonly TimeSpan _retention;
    private readonly TimeProvider _time;

    public TableConversationLog(AzureTablesStore store, TimeSpan retention, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), "Retention must be positive.");
        }

        _retention = retention;
        _time = time ?? TimeProvider.System;
    }

    public async Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default)
    {
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        var rows = await ReadTurnsAsync(id, cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return null;
        }

        var startedAt = rows[0].GetDateTimeOffset("StartedAt") ?? rows[0].GetDateTimeOffset("At")!.Value;
        if (startedAt < _time.GetUtcNow() - _retention)
        {
            return null;
        }

        var turns = rows.Select(row => new ConversationTurn(
            row.GetDateTimeOffset("At")!.Value,
            row.GetString("Question") ?? "",
            row.GetString("Answer") ?? "",
            JsonSerializer.Deserialize<List<string>>(row.GetString("Tools") ?? "[]") ?? [])
        {
            HistoryNote = row.GetString("HistoryNote"),
        }).ToList();
        return new Conversation(id, startedAt, turns)
        {
            Source = SourceTag.TryParse(rows[0].GetString("Source"), out var source) ? source : null,
        };
    }

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, null, cancellationToken);

    public async Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        for (var attempt = 0; attempt < AzureTablesStore.MaxAttempts; attempt++)
        {
            var existing = await ReadTurnsAsync(id, cancellationToken, select: ["RowKey", "StartedAt"]).ConfigureAwait(false);
            var startedAt = existing.Count > 0 ? existing[0].GetDateTimeOffset("StartedAt") ?? turn.At : turn.At;
            var entity = new TableEntity(id.Value, (existing.Count + 1).ToString("D6", System.Globalization.CultureInfo.InvariantCulture))
            {
                ["StartedAt"] = startedAt,
                ["At"] = turn.At,
                ["Question"] = Cut(turn.Question),
                ["Answer"] = Cut(turn.Answer),
                ["Tools"] = JsonSerializer.Serialize(turn.ToolsCalled),
            };
            if (turn.HistoryNote is { } note)
            {
                entity["HistoryNote"] = Cut(note);
            }

            if (existing.Count == 0 && source is { } tag)
            {
                entity["Source"] = tag.Value;
            }

            try
            {
                await _store.Conversations.AddEntityAsync(entity, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (RequestFailedException ex) when (AzureTablesStore.IsLostRace(ex))
            {
                await AzureTablesStore.BackOffAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("The conversation log is too busy to write right now.");
    }

    /// <summary>Deletes every turn of conversations that started before the retention period.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        var cutoff = _time.GetUtcNow() - _retention;
        var filter = TableClient.CreateQueryFilter($"StartedAt lt {cutoff}");
        var expired = new List<TableEntity>();
        await foreach (var row in _store.Conversations.QueryAsync<TableEntity>(filter, select: ["PartitionKey", "RowKey"], cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            expired.Add(row);
        }

        return await AzureTablesStore.DeleteAllAsync(_store.Conversations, expired, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<TableEntity>> ReadTurnsAsync(ConversationId id, CancellationToken cancellationToken, IEnumerable<string>? select = null)
    {
        var rows = new List<TableEntity>();
        var filter = TableClient.CreateQueryFilter($"PartitionKey eq {id.Value}");
        await foreach (var row in _store.Conversations.QueryAsync<TableEntity>(filter, select: select, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            rows.Add(row);
        }

        // Row keys are zero-padded turn numbers, and the service returns them in order; sort anyway to be safe.
        rows.Sort((a, b) => string.CompareOrdinal(a.RowKey, b.RowKey));
        return rows;
    }

    private static string Cut(string text) => text.Length <= MaxTextLength ? text : text[..MaxTextLength];
}
