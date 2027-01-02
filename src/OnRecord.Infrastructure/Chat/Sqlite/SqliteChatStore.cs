using Microsoft.Data.Sqlite;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>
/// One SQLite database file for the usage limits, used human-check challenges and the conversation log. The default store for a self-hosted
/// deployment: no service to run, and the data survives restarts as long as the file sits on a persistent disk (a
/// container volume, for example). Fits one server, or several processes on the same machine; servers on different
/// machines need a shared store such as Azure Table Storage instead, because SQLite locking is unreliable on network
/// file shares.
/// </summary>
public sealed class SqliteChatStore
{
    private const string Schema = """
        PRAGMA journal_mode = WAL;
        CREATE TABLE IF NOT EXISTS usage_budget (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            ledger TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS usage_clients (
            client_key TEXT PRIMARY KEY,
            asked TEXT NOT NULL,
            empty_after INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS usage_clients_empty_after ON usage_clients (empty_after);
        CREATE TABLE IF NOT EXISTS spent_challenges (
            challenge TEXT PRIMARY KEY,
            expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS spent_challenges_expires_at ON spent_challenges (expires_at);
        CREATE TABLE IF NOT EXISTS conversations (
            id TEXT PRIMARY KEY,
            started_at INTEGER NOT NULL,
            source TEXT
        );
        CREATE INDEX IF NOT EXISTS conversations_started_at ON conversations (started_at);
        CREATE TABLE IF NOT EXISTS conversation_turns (
            conversation_id TEXT NOT NULL REFERENCES conversations (id) ON DELETE CASCADE,
            turn INTEGER NOT NULL,
            at INTEGER NOT NULL,
            question TEXT NOT NULL,
            answer TEXT NOT NULL,
            tools TEXT NOT NULL,
            history_note TEXT,
            reply_kind TEXT,
            PRIMARY KEY (conversation_id, turn)
        );
        """;

    private readonly string _connectionString;
    private readonly Lazy<bool> _ready;

    /// <param name="path">The database file. Its folder is created if needed.</param>
    public SqliteChatStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            ForeignKeys = true,
            // Waits this long for another writer's lock before giving up.
            DefaultTimeout = 30,
        }.ToString();
        _ready = new Lazy<bool>(CreateSchema, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The full path of the database file.</summary>
    public string Path { get; }

    /// <summary>Opens a connection with foreign keys on. The schema is created on first use.</summary>
    internal async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        _ = _ready.Value;
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>Creates the file and tables now, so a bad path stops the server at startup.</summary>
    public void EnsureCreated() => _ = _ready.Value;

    private bool CreateSchema()
    {
        var folder = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
        AddMissingColumns(connection);
        return true;
    }

    /// <summary>Brings a file made by an older version up to date. Each step only adds; nothing is rewritten.</summary>
    private static void AddMissingColumns(SqliteConnection connection)
    {
        AddTextColumn(connection, "conversations", "source");
        AddTextColumn(connection, "conversation_turns", "history_note");
        AddTextColumn(connection, "conversation_turns", "reply_kind");
    }

    private static void AddTextColumn(SqliteConnection connection, string table, string column)
    {
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column";
        columns.Parameters.AddWithValue("$table", table);
        columns.Parameters.AddWithValue("$column", column);
        if ((long)columns.ExecuteScalar()! == 0)
        {
            using var add = connection.CreateCommand();
            add.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} TEXT";
            try
            {
                add.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
            {
                // Another process sharing the file added it first.
            }
        }
    }
}
