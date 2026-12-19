using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;

namespace OnRecord.Application.Tests;

/// <summary>The link source tag (<c>?from=</c>): kept once per new conversation, and only when the owner listed it.</summary>
public class ChatSourceTagTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _options = new() { SourceTags = ["newsletter", "business-card"] };

    private AnswerVisitorQuestion Chat(ScriptedModel model)
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return new AnswerVisitorQuestion(model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, _options);
    }

    private static VisitorQuestion Ask(string text, string? source, ConversationId? id = null) =>
        new(text, id, "client-1") { Source = source };

    private SourceTag? LoggedSource(ChatAnswer answer) => _log.Conversations[answer.ConversationId!.Value].Source;

    [Theory]
    [InlineData("newsletter", "newsletter")]
    [InlineData(" Business-Card ", "business-card")]
    public async Task Keeps_an_approved_tag_with_a_new_conversation(string sent, string kept)
    {
        var answer = await Chat(new ScriptedModel(ScriptedModel.Say("Jordan works at Fabrikam."))).AskAsync(Ask("Where does Jordan work?", sent));

        Assert.Equal(kept, LoggedSource(answer)?.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("podcast")]
    [InlineData("newsletter-and-business-card")]
    [InlineData("news letter")]
    [InlineData("newsletter?utm=1")]
    public async Task Drops_a_missing_unknown_or_malformed_tag(string? sent)
    {
        var answer = await Chat(new ScriptedModel(ScriptedModel.Say("Jordan works at Fabrikam."))).AskAsync(Ask("Where does Jordan work?", sent));

        Assert.True(answer.ConversationId.HasValue);
        Assert.Null(LoggedSource(answer));
    }

    [Fact]
    public async Task A_follow_up_never_changes_the_source()
    {
        var chat = Chat(new ScriptedModel(
            ScriptedModel.Say("Jordan works at Fabrikam."),
            ScriptedModel.Say("Since 2021.")));
        var first = await chat.AskAsync(Ask("Where does Jordan work?", "newsletter"));

        var second = await chat.AskAsync(Ask("Since when?", "business-card", first.ConversationId));

        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Equal(2, _log.Conversations[first.ConversationId!.Value].Turns.Count);
        Assert.Equal("newsletter", LoggedSource(second)?.Value);
    }

    [Fact]
    public async Task Small_talk_that_starts_a_chat_keeps_the_tag_too()
    {
        var model = new ScriptedModel();

        var answer = await Chat(model).AskAsync(Ask("Hi", "newsletter"));

        Assert.Equal(ChatOutcome.SmallTalk, answer.Outcome);
        Assert.Equal("newsletter", LoggedSource(answer)?.Value);
    }

    [Fact]
    public async Task Keeps_no_tag_when_the_owner_lists_none()
    {
        _options.SourceTags = [];

        var answer = await Chat(new ScriptedModel(ScriptedModel.Say("Jordan works at Fabrikam."))).AskAsync(Ask("Where does Jordan work?", "newsletter"));

        Assert.Null(LoggedSource(answer));
    }

    [Theory]
    [InlineData("")]
    [InlineData("news letter")]
    [InlineData("newsletter_2026")]
    [InlineData("a-tag-that-is-far-too-long")]
    public void Settings_refuse_a_tag_that_is_not_a_short_label(string tag)
    {
        var options = new ChatOptions { SourceTags = ["newsletter", tag] };

        var error = Assert.Throws<ArgumentException>(options.Validate);
        Assert.Contains("Chat:SourceTags", error.Message);
    }

    [Theory]
    [InlineData("newsletter", true)]
    [InlineData("NEWSLETTER", true)]
    [InlineData("abcdefghijklmnopqrstuvwx", true)]
    [InlineData("abcdefghijklmnopqrstuvwxy", false)]
    [InlineData("caf\u00e9", false)]
    [InlineData("<b>", false)]
    public void A_tag_is_up_to_24_letters_digits_or_hyphens(string text, bool valid)
    {
        Assert.Equal(valid, SourceTag.TryParse(text, out var tag));
        if (valid)
        {
            Assert.Equal(text.ToLowerInvariant(), tag!.Value.Value);
        }
    }
}
