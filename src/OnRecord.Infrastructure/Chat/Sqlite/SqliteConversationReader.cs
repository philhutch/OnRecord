using Microsoft.Data.Sqlite;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>
/// Reads the conversation log from the SQLite file that the chat API writes, from another process on the same machine.
/// It opens the file read-only. SQLite still needs to write its own small helper files beside it, so the folder can't be
/// mounted read-only.
/// </summary>
public sealed class SqliteConversationReader : IConversationReader
{
    private readonly string _path;
    private readonly string _connectionString;

    /// <param name="path">The database file. It is never created here.</param>
    public SqliteConversationReader(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            // A pooled connection would keep the file open after the chat API has stopped.
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString();
    }

    public async Task<IReadOnlyList<Conversation>> ListAsync(DateTimeOffset startedSince, CancellationToken cancellationToken = default)
    {
        if (!DatabaseExists())
        {
            return [];
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var columns = await ColumnsAsync(connection, cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
        {
            return []; // The chat API has made the file, but not its tables yet.
        }

        // The chat API adds the newer columns when it starts. Until then they read as empty.
        string Column(string table, string name) => columns.Contains((table, name)) ? $"{table}.{name}" : "NULL";
        await using var read = connection.CreateCommand();
        read.CommandText = $"""
            SELECT conversations.id, conversations.started_at, {Column("conversations", "source")},
                {string.Join(", ", SqliteConversationRows.TurnColumns.Select(name => Column("conversation_turns", name)))}
            FROM conversations JOIN conversation_turns ON conversation_turns.conversation_id = conversations.id
            WHERE conversations.started_at >= $since
            ORDER BY conversations.started_at DESC, conversations.id, conversation_turns.turn
            """;
        read.Parameters.AddWithValue("$since", startedSince.UtcTicks);

        var conversations = new List<Conversation>();
        var turns = new List<ConversationTurn>();
        string? current = null;
        await using var rows = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await rows.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.GetString(0) != current)
            {
                current = rows.GetString(0);
                turns = [];
                if (ConversationId.TryParse(current, out var id))
                {
                    conversations.Add(new Conversation(id.Value, new DateTimeOffset(rows.GetInt64(1), TimeSpan.Zero), turns)
                    {
                        Source = SqliteConversationRows.Source(rows, 2),
                    });
                }
            }

            turns.Add(SqliteConversationRows.Turn(rows, 3));
        }

        return conversations;
    }

    /// <summary>
    /// Whether the chat API has made its file yet. <see cref="File.Exists(string)"/> also says no when the folder refuses
    /// access, which would make a missing permission look like an empty log. This throws instead.
    /// </summary>
    private bool DatabaseExists()
    {
        try
        {
            _ = File.GetAttributes(_path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static async Task<HashSet<(string Table, string Name)>> ColumnsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var list = connection.CreateCommand();
        list.CommandText = """
            SELECT 'conversations', name FROM pragma_table_info('conversations')
            UNION ALL SELECT 'conversation_turns', name FROM pragma_table_info('conversation_turns')
            """;
        var columns = new HashSet<(string, string)>();
        await using var rows = await list.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await rows.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add((rows.GetString(0), rows.GetString(1)));
        }

        return columns;
    }
}
