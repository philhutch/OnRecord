using OnRecord.Application.Chat;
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
}
