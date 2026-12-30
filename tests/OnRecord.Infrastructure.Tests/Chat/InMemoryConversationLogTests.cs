using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.Tests.Chat;

public class InMemoryConversationLogTests
{
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Keeps_turns_in_order_under_one_id()
    {
        var log = new InMemoryConversationLog(TimeSpan.FromDays(90), _time);
        var id = ConversationId.New();

        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Q1", "A1", []));
        await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(1), "Q2", "A2", ["get_profile"]));

        var conversation = await log.GetAsync(id);
        Assert.NotNull(conversation);
        Assert.Equal(_time.Now, conversation.StartedAt);
        Assert.Equal(["Q1", "Q2"], conversation.Turns.Select(t => t.Question));
        Assert.Null(await log.GetAsync(ConversationId.New()));
    }

    [Fact]
    public async Task Keeps_what_the_chat_model_gets_of_a_posting()
    {
        var log = new InMemoryConversationLog(TimeSpan.FromDays(90), _time);
        var id = ConversationId.New();

        await log.AppendAsync(id, new ConversationTurn(_time.Now, "A posting", "The result", ["match_job_posting"]) { HistoryNote = "C#." });

        Assert.Equal("C#.", (await log.GetAsync(id))!.Turns.Single().HistoryNote);
    }

    [Fact]
    public async Task Keeps_the_source_tag_from_the_first_turn_only()
    {
        var log = new InMemoryConversationLog(TimeSpan.FromDays(90), _time);
        var id = ConversationId.New();
        SourceTag.TryParse("newsletter", out var newsletter);
        SourceTag.TryParse("business-card", out var card);

        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Q1", "A1", []), newsletter);
        await log.AppendAsync(id, new ConversationTurn(_time.Now.AddMinutes(1), "Q2", "A2", []), card);

        Assert.Equal(newsletter, (await log.GetAsync(id))!.Source);
    }

    [Fact]
    public async Task Forgets_a_conversation_after_the_retention_period()
    {
        var log = new InMemoryConversationLog(TimeSpan.FromDays(90), _time);
        var id = ConversationId.New();
        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Q", "A", []));

        _time.Now = _time.Now.AddDays(89);
        Assert.NotNull(await log.GetAsync(id));

        _time.Now = _time.Now.AddDays(2);
        Assert.Null(await log.GetAsync(id));
    }

    [Fact]
    public async Task An_expired_conversation_is_hidden_even_between_clean_ups()
    {
        var log = new InMemoryConversationLog(TimeSpan.FromMinutes(5), _time);
        var id = ConversationId.New();
        await log.AppendAsync(id, new ConversationTurn(_time.Now, "Q", "A", []));

        _time.Now = _time.Now.AddSeconds(290);
        Assert.NotNull(await log.GetAsync(id)); // a clean-up runs here; the chat hasn't expired yet

        _time.Now = _time.Now.AddSeconds(20); // expired, and too soon for another clean-up
        Assert.Null(await log.GetAsync(id));
    }
}
