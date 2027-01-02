using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat.Sqlite;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>The same rules as <see cref="InMemoryConversationLogTests"/>, plus what only a durable store must do.</summary>
public class DurableConversationLogTests
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Keeps_turns_in_order_across_restarts(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        var id = ConversationId.New();

        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Has Jordan used Azure?", "Yes, at Contoso.", ["search_record"]));
        await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(1), "Which year?", "From 2021.", ["get_role", "get_project"]));

        var conversation = await place.Log(Retention, _time).GetAsync(id);
        Assert.NotNull(conversation);
        Assert.Equal(_time.Now, conversation.StartedAt);
        Assert.Equal(["Has Jordan used Azure?", "Which year?"], conversation.Turns.Select(t => t.Question));
        Assert.Equal(["From 2021."], conversation.Turns.Skip(1).Select(t => t.Answer));
        Assert.Equal(["get_role", "get_project"], conversation.Turns[1].ToolsCalled);
        Assert.Equal(_time.Now.AddMinutes(1), conversation.Turns[1].At);
        Assert.Null(await log.GetAsync(ConversationId.New()));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Keeps_what_the_chat_model_gets_of_a_posting(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        var id = ConversationId.New();

        await log.AppendAsync(id, new ConversationTurn(_time.Now, "A posting", "The result", ["match_job_posting"]) { HistoryNote = "C#." });
        await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(1), "Q", "A", []));

        var turns = (await place.Log(Retention, _time).GetAsync(id))!.Turns;
        Assert.Equal(["C#.", null], turns.Select(t => t.HistoryNote));
        Assert.Equal(["match_job_posting"], turns[0].ToolsCalled);
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Hides_then_deletes_a_conversation_after_the_retention_period(string kind)
    {
        var log = DurableStores.NewLocation(kind).Log(Retention, _time);
        var old = ConversationId.New();
        await log.AppendAsync(old, new ConversationTurn(_time.Now, "Q", "A", []));
        await log.AppendAsync(old, new ConversationTurn(_time.Now.AddDays(10), "Q2", "A2", []));
        var fresh = ConversationId.New();
        await log.AppendAsync(fresh, new ConversationTurn(_time.Now.AddDays(5), "Q", "A", []));

        _time.Now = _time.Now.AddDays(89);
        Assert.NotNull(await log.GetAsync(old));

        _time.Now = _time.Now.AddDays(2); // counted from the start, not the last turn
        Assert.Null(await log.GetAsync(old));
        Assert.True(await ((IStoreMaintenance)log).PurgeExpiredAsync() > 0);
        Assert.Null(await log.GetAsync(old));
        Assert.NotNull(await log.GetAsync(fresh));
        Assert.Equal(0, await ((IStoreMaintenance)log).PurgeExpiredAsync());
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Appends_leave_deleting_to_the_cleanup_job(string kind)
    {
        var log = DurableStores.NewLocation(kind).Log(Retention, _time);
        var old = ConversationId.New();
        await log.AppendAsync(old, new ConversationTurn(_time.Now, "Q", "A", []));

        _time.Now = _time.Now.AddDays(91);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));

        // A visitor's turn never runs housekeeping, so the expired conversation is still there for cleanup to count.
        Assert.True(await ((IStoreMaintenance)log).PurgeExpiredAsync() > 0);
    }

    [Fact]
    public async Task Sqlite_cleanup_deletes_the_turns_of_expired_conversations()
    {
        var place = DurableStores.NewLocation("sqlite");
        var log = place.Log(Retention, _time);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));

        _time.Now = _time.Now.AddDays(91);
        Assert.Equal(2, await ((IStoreMaintenance)log).PurgeExpiredAsync());

        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={place.Where};Pooling=False");
        await connection.OpenAsync();
        await using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM conversation_turns";
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Concurrent_appends_from_several_instances_keep_every_turn(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var logs = Enumerable.Range(0, 3).Select(_ => place.Log(Retention, _time)).ToList();
        var id = ConversationId.New();

        await Task.WhenAll(Enumerable.Range(0, 9).Select(i =>
            Task.Run(() => logs[i % logs.Count].AppendAsync(id, new ConversationTurn(_time.Now.AddSeconds(i), $"Q{i}", "A", [])))));

        var conversation = await logs[0].GetAsync(id);
        Assert.NotNull(conversation);
        Assert.Equal(9, conversation.Turns.Select(t => t.Question).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Overlapping_cleanups_delete_each_turn_once_and_count_it_once(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        for (var c = 0; c < 3; c++)
        {
            var id = ConversationId.New();
            for (var t = 0; t < 4; t++)
            {
                await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(t), $"Q{t}", "A", []));
            }
        }

        _time.Now = _time.Now.AddDays(91);
        var counts = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            Task.Run(() => ((IStoreMaintenance)place.Log(Retention, _time)).PurgeExpiredAsync())));

        // SQLite counts conversations, Table Storage counts turn rows; either way nothing is counted twice.
        Assert.True((kind == "sqlite" ? 3 : 12) == counts.Sum(), string.Join(",", counts));
        Assert.Equal(0, await ((IStoreMaintenance)log).PurgeExpiredAsync());
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Keeps_the_source_tag_from_the_first_turn_only(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var log = place.Log(Retention, _time);
        SourceTag.TryParse("newsletter", out var newsletter);
        SourceTag.TryParse("business-card", out var card);
        var tagged = ConversationId.New();
        var untagged = ConversationId.New();

        await log.AppendAsync(tagged, new ConversationTurn(_time.Now, "Q", "A", []), newsletter);
        await log.AppendAsync(tagged, new ConversationTurn(_time.Now.AddMinutes(1), "Q2", "A2", []), card);
        await log.AppendAsync(untagged, new ConversationTurn(_time.Now, "Q", "A", []));
        await log.AppendAsync(untagged, new ConversationTurn(_time.Now.AddMinutes(1), "Q2", "A2", []), card);

        var restarted = place.Log(Retention, _time);
        Assert.Equal(newsletter, (await restarted.GetAsync(tagged))!.Source);
        Assert.Equal(2, (await restarted.GetAsync(tagged))!.Turns.Count);
        Assert.Null((await restarted.GetAsync(untagged))!.Source);
    }

    [Fact]
    public async Task Sqlite_adds_the_columns_that_a_file_from_an_older_version_lacks()
    {
        var path = Path.Combine(Path.GetTempPath(), "onrecord-tests", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var old = ConversationId.New();
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var create = connection.CreateCommand();
            create.CommandText = $"""
                CREATE TABLE conversations (id TEXT PRIMARY KEY, started_at INTEGER NOT NULL);
                CREATE TABLE conversation_turns (
                    conversation_id TEXT NOT NULL REFERENCES conversations (id) ON DELETE CASCADE,
                    turn INTEGER NOT NULL, at INTEGER NOT NULL, question TEXT NOT NULL, answer TEXT NOT NULL,
                    tools TEXT NOT NULL, PRIMARY KEY (conversation_id, turn));
                INSERT INTO conversations VALUES ('{old.Value}', {_time.Now.UtcTicks});
                INSERT INTO conversation_turns VALUES ('{old.Value}', 1, {_time.Now.UtcTicks}, 'Q', 'A', '[]');
                """;
            await create.ExecuteNonQueryAsync();
        }

        var log = new SqliteConversationLog(new SqliteChatStore(path), Retention, _time);
        SourceTag.TryParse("newsletter", out var newsletter);
        var fresh = ConversationId.New();
        await log.AppendAsync(fresh, new ConversationTurn(_time.Now, "Q", "A", []) { HistoryNote = "C#.", ReplyKind = ChatReplyKind.Record }, newsletter);

        Assert.Null((await log.GetAsync(old))!.Source);
        var kept = (await log.GetAsync(old))!.Turns.Single();
        Assert.Equal(("Q", null), (kept.Question, kept.HistoryNote));
        Assert.Null(kept.ReplyKind);
        Assert.Equal(ChatReplyKind.Record, (await log.GetAsync(fresh))!.Turns.Single().ReplyKind);
        Assert.Equal(newsletter, (await log.GetAsync(fresh))!.Source);
        Assert.Equal("C#.", (await log.GetAsync(fresh))!.Turns.Single().HistoryNote);
    }

    [Fact]
    public async Task Sqlite_counts_conversations_by_source_with_the_documented_query()
    {
        // The query uses the real clock, so the conversations do too.
        _time.Now = DateTimeOffset.UtcNow;
        var place = DurableStores.NewLocation("sqlite");
        var log = place.Log(Retention, _time);
        SourceTag.TryParse("newsletter", out var newsletter);
        SourceTag.TryParse("business-card", out var card);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []), newsletter);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []), newsletter);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []), card);
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now, "Q", "A", []));
        // Expired an hour ago and not yet cleaned up: not counted.
        await log.AppendAsync(ConversationId.New(), new ConversationTurn(_time.Now.AddDays(-90).AddHours(-1), "Q", "A", []), card);

        // The query in docs/hosting.md, "Counting chats by source".
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={place.Where};Pooling=False");
        await connection.OpenAsync();
        await using var count = connection.CreateCommand();
        count.CommandText = """
            SELECT COALESCE(source, '(none)') AS source, COUNT(*) AS chats FROM conversations
              WHERE started_at >= (CAST(strftime('%s', 'now', '-90 days') AS INTEGER) + 62135596800) * 10000000
              GROUP BY 1 ORDER BY 2 DESC, 1
            """;
        var rows = new List<string>();
        await using var reader = await count.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add($"{reader.GetString(0)}={reader.GetInt64(1)}");
        }

        Assert.Equal(["newsletter=2", "(none)=1", "business-card=1"], rows);
    }
}
