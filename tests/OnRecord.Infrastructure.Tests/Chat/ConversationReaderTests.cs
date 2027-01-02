using Azure.Data.Tables;
using Azure.Data.Tables.Sas;
using Microsoft.Data.Sqlite;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.AzureTables;
using OnRecord.Infrastructure.Chat.Sqlite;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>What the chat API's log writes, the owner's reader must read, in every store that two processes can share.</summary>
public class ConversationReaderTests
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Reads_back_everything_that_the_chat_logged(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        SourceTag.TryParse("newsletter", out var newsletter);
        var chat = ConversationId.New();
        await log.AppendAsync(chat, new ConversationTurn(_time.Now, "¿Jordan usa Azure?", "Sí, en Contoso.", ["check_question", "find_evidence"])
        {
            HistoryNote = "Yes, at Contoso.",
            ReplyKind = ChatReplyKind.Record,
        }, newsletter);
        await log.AppendAsync(chat, new ConversationTurn(_time.Now.AddMinutes(1), "Conferences?", "That isn't on record.", []) { ReplyKind = ChatReplyKind.Unknown });
        var posting = ConversationId.New();
        await log.AppendAsync(posting, new ConversationTurn(_time.Now.AddHours(1), "Senior developer\nC#", "Found on record", ["match_job_posting"]) { HistoryNote = "C#." });

        var read = await place.Reader().ListAsync(_time.Now.AddDays(-90));

        // Compared with what the chat API itself reads, field by field, so a new field that only one side knows fails here.
        Assert.Equal([posting, chat], read.Select(c => c.Id));
        foreach (var conversation in read)
        {
            Assert.Equivalent(await log.GetAsync(conversation.Id), conversation, strict: true);
        }

        var turns = read[1].Turns;
        Assert.Equal(newsletter, read[1].Source);
        Assert.Equal([ChatReplyKind.Record, ChatReplyKind.Unknown], turns.Select(t => t.ReplyKind));
        Assert.Equal(["Yes, at Contoso.", null], turns.Select(t => t.RecordDraft));
        Assert.Equal((true, null, null), (read[0].Turns[0].IsJobPosting, read[0].Turns[0].RecordDraft, read[0].Turns[0].ReplyKind));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Leaves_out_conversations_that_started_earlier_whole(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        var old = ConversationId.New();
        await log.AppendAsync(old, new ConversationTurn(_time.Now.AddDays(-91), "Q", "A", []));
        await log.AppendAsync(old, new ConversationTurn(_time.Now.AddDays(-89), "Q2", "A2", []));
        var onTime = ConversationId.New();
        await log.AppendAsync(onTime, new ConversationTurn(_time.Now.AddDays(-90), "Q", "A", []));

        var read = await place.Reader().ListAsync(_time.Now.AddDays(-90));

        Assert.Equal(onTime, Assert.Single(read).Id);
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task A_store_that_does_not_exist_is_empty_and_stays_that_way(string kind)
    {
        var place = DurableStores.NewLocation(kind);

        Assert.Empty(await place.Reader().ListAsync(_time.Now));

        if (kind == "sqlite")
        {
            Assert.False(File.Exists(place.Where));
        }
        else
        {
            var tables = new TableServiceClient(Environment.GetEnvironmentVariable(DurableStores.TablesVariable));
            Assert.Empty(tables.Query(t => t.Name == place.Where + "Conversations").ToList());
        }
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Reads_more_turns_than_fit_in_one_page_of_the_service(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);

        // 1,010 turns in 101 chats: Table Storage returns at most 1,000 rows at a time.
        await Parallel.ForEachAsync(Enumerable.Range(0, 101), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (c, cancel) =>
        {
            var id = ConversationId.New();
            for (var t = 0; t < 10; t++)
            {
                await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(c).AddSeconds(t), $"Q{t}", "A", []), cancel);
            }
        });

        var read = await place.Reader().ListAsync(_time.Now);

        Assert.Equal(101, read.Count);
        Assert.Equal(read.OrderByDescending(c => c.StartedAt).Select(c => c.Id), read.Select(c => c.Id));
        Assert.All(read, c => Assert.Equal(Enumerable.Range(0, 10).Select(t => $"Q{t}"), c.Turns.Select(t => t.Question)));
    }

    [Fact]
    public async Task Table_Storage_needs_no_write_access()
    {
        if (Environment.GetEnvironmentVariable(DurableStores.TablesVariable) is not { Length: > 0 } connection)
        {
            return; // Runs where DurableStores tests Table Storage, as CI does.
        }

        var place = DurableStores.NewLocation("tables");
        await place.Log(Retention, _time).AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));
        var table = new TableClient(connection, place.Where + "Conversations");
        AzureTablesStore With(TableSasPermissions permissions)
        {
            // A short-lived token for this table alone, made here and never stored.
            var settings = new Dictionary<string, string>
            {
                ["TableEndpoint"] = table.Uri.GetLeftPart(UriPartial.Path)[..^(table.Name.Length + 1)],
                ["SharedAccessSignature"] = table.GenerateSasUri(permissions, DateTimeOffset.UtcNow.AddMinutes(10)).Query.TrimStart('?'),
            };
            return new(new AzureTablesOptions
            {
                ConnectionString = string.Join(';', settings.Select(s => $"{s.Key}={s.Value}")),
                TablePrefix = place.Where,
            });
        }

        Assert.Single(await new TableConversationReader(With(TableSasPermissions.Read)).ListAsync(_time.Now));

        // The chat API's own log creates its tables first, which is why the page has a reader of its own.
        await Assert.ThrowsAsync<Azure.RequestFailedException>(() =>
            new TableConversationLog(With(TableSasPermissions.Read), Retention, _time).GetAsync(ConversationId.New()));

        // Access that is refused is an error, never an empty log.
        await Assert.ThrowsAsync<Azure.RequestFailedException>(() =>
            new TableConversationReader(With(TableSasPermissions.Add)).ListAsync(_time.Now));
    }

    [Fact]
    public async Task Sqlite_reads_while_the_chat_writes_and_after_it_has_stopped()
    {
        var place = DurableStores.NewLocation("sqlite");
        var log = place.Log(Retention, _time);
        var id = ConversationId.New();
        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Q1", "A", []));

        await using (var writer = new SqliteConnection($"Data Source={place.Where};Pooling=False"))
        {
            // Another turn is half written: the reader doesn't wait for it, and doesn't see it.
            await writer.OpenAsync();
            await using var transaction = writer.BeginTransaction();
            await using var insert = writer.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT INTO conversation_turns (conversation_id, turn, at, question, answer, tools) VALUES ('{id.Value}', 2, 0, 'Q2', 'A', '[]')";
            await insert.ExecuteNonQueryAsync();
            Assert.Single(Assert.Single(await place.Reader().ListAsync(_time.Now)).Turns);
            await transaction.CommitAsync();
        }

        // The last connection to close tidies the helper files away, as when the chat API stops.
        SqliteConnection.ClearAllPools();
        Assert.False(File.Exists(place.Where + "-wal"));
        Assert.Equal(2, Assert.Single(await place.Reader().ListAsync(_time.Now)).Turns.Count);
    }

    [Fact]
    public async Task Sqlite_access_that_is_refused_is_an_error_and_never_an_empty_log()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
        {
            return; // Needs Unix file permissions, which an administrator isn't held to. Runs in CI.
        }

        // In a folder of its own, because the other tests share one.
        var folder = Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N"));
        var place = new DurableStores.Location("sqlite", Path.Combine(folder, "onrecord.db"));
        await place.Log(Retention, _time).AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));
        SqliteConnection.ClearAllPools();
        var folderMode = File.GetUnixFileMode(folder);

        // The folder can't be entered, so whether the file is there can't be known.
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => place.Reader().ListAsync(_time.Now));
        }
        finally
        {
            File.SetUnixFileMode(folder, folderMode);
        }

        // The file is there, but can't be read.
        File.SetUnixFileMode(place.Where, UnixFileMode.None);
        await Assert.ThrowsAsync<SqliteException>(() => place.Reader().ListAsync(_time.Now));
    }

    [Fact]
    public async Task Sqlite_reads_a_file_from_an_older_version_without_changing_it()
    {
        var place = DurableStores.NewLocation("sqlite");
        Directory.CreateDirectory(Path.GetDirectoryName(place.Where)!);
        var id = ConversationId.New();
        await using (var connection = new SqliteConnection($"Data Source={place.Where};Pooling=False"))
        {
            await connection.OpenAsync();
            Assert.Empty(await place.Reader().ListAsync(_time.Now)); // No tables yet.
            await using var create = connection.CreateCommand();
            create.CommandText = $"""
                CREATE TABLE conversations (id TEXT PRIMARY KEY, started_at INTEGER NOT NULL);
                CREATE TABLE conversation_turns (
                    conversation_id TEXT NOT NULL, turn INTEGER NOT NULL, at INTEGER NOT NULL, question TEXT NOT NULL,
                    answer TEXT NOT NULL, tools TEXT NOT NULL, PRIMARY KEY (conversation_id, turn));
                INSERT INTO conversations VALUES ('{id.Value}', {_time.Now.UtcTicks});
                INSERT INTO conversation_turns VALUES ('{id.Value}', 1, {_time.Now.UtcTicks}, 'Q', 'A', '[]');
                """;
            await create.ExecuteNonQueryAsync();
        }

        var before = await File.ReadAllBytesAsync(place.Where);
        var conversation = Assert.Single(await place.Reader().ListAsync(_time.Now));

        Assert.Equal((id, null), (conversation.Id, conversation.Source));
        Assert.Equal(("Q", null), (conversation.Turns[0].Question, conversation.Turns[0].ReplyKind));
        Assert.Equal(before, await File.ReadAllBytesAsync(place.Where));
    }
}
