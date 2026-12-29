using System.Text.Json;
using Microsoft.Data.Sqlite;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>
/// The conversation log in a SQLite file. Same rules as <see cref="InMemoryConversationLog"/>: a conversation is
/// dropped once <c>retention</c> has passed since it started. Expired conversations are hidden on read and deleted
/// by <see cref="PurgeExpiredAsync"/>, which the host's cleanup timer or <c>--cleanup</c> job runs, never a
/// visitor's request.
/// </summary>
public sealed class SqliteConversationLog : IConversationLog, IStoreMaintenance
{
    private readonly SqliteChatStore _store;
    private readonly TimeSpan _retention;
    private readonly TimeProvider _time;

    public SqliteConversationLog(SqliteChatStore store, TimeSpan retention, TimeProvider? time = null)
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
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var head = connection.CreateCommand();
        head.CommandText = "SELECT started_at, source FROM conversations WHERE id = $id AND started_at >= $cutoff";
        head.Parameters.AddWithValue("$id", id.Value);
        head.Parameters.AddWithValue("$cutoff", Cutoff.UtcTicks);
        long startedTicks;
        SourceTag? source;
        await using (var headRow = await head.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await headRow.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            startedTicks = headRow.GetInt64(0);
            source = !headRow.IsDBNull(1) && SourceTag.TryParse(headRow.GetString(1), out var tag) ? tag : null;
        }

        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT at, question, answer, tools, history_note FROM conversation_turns WHERE conversation_id = $id ORDER BY turn";
        read.Parameters.AddWithValue("$id", id.Value);
        var turns = new List<ConversationTurn>();
        await using var rows = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await rows.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            turns.Add(new ConversationTurn(
                new DateTimeOffset(rows.GetInt64(0), TimeSpan.Zero),
                rows.GetString(1),
                rows.GetString(2),
                JsonSerializer.Deserialize<List<string>>(rows.GetString(3)) ?? [])
            {
                HistoryNote = rows.IsDBNull(4) ? null : rows.GetString(4),
            });
        }

        return new Conversation(id, new DateTimeOffset(startedTicks, TimeSpan.Zero), turns) { Source = source };
    }

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, null, cancellationToken);

    public async Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(turn);

        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction();
        await using var head = connection.CreateCommand();
        head.Transaction = transaction;
        // The source is set only by the insert that starts the conversation; a later turn leaves it as it is.
        head.CommandText = "INSERT INTO conversations (id, started_at, source) VALUES ($id, $at, $source) ON CONFLICT (id) DO NOTHING";
        head.Parameters.AddWithValue("$id", id.Value);
        head.Parameters.AddWithValue("$at", turn.At.UtcTicks);
        head.Parameters.AddWithValue("$source", source is { } tag ? tag.Value : DBNull.Value);
        await head.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO conversation_turns (conversation_id, turn, at, question, answer, tools, history_note)
            VALUES ($id, (SELECT COALESCE(MAX(turn), 0) + 1 FROM conversation_turns WHERE conversation_id = $id), $at, $question, $answer, $tools, $note)
            """;
        insert.Parameters.AddWithValue("$id", id.Value);
        insert.Parameters.AddWithValue("$at", turn.At.UtcTicks);
        insert.Parameters.AddWithValue("$question", turn.Question);
        insert.Parameters.AddWithValue("$answer", turn.Answer);
        insert.Parameters.AddWithValue("$tools", JsonSerializer.Serialize(turn.ToolsCalled));
        insert.Parameters.AddWithValue("$note", turn.HistoryNote is { } note ? note : DBNull.Value);
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes conversations (and their turns) that started before the retention period.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var delete = connection.CreateCommand();
        delete.CommandText = "DELETE FROM conversations WHERE started_at < $cutoff";
        delete.Parameters.AddWithValue("$cutoff", Cutoff.UtcTicks);
        return await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private DateTimeOffset Cutoff => _time.GetUtcNow() - _retention;
}
