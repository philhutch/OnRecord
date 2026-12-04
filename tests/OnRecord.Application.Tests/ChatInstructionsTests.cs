using OnRecord.Application.Chat;

namespace OnRecord.Application.Tests;

public class ChatInstructionsTests
{
    [Fact]
    public void Lists_declined_topics_and_adds_the_owners_own_rules_last()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge(), "Keep answers to three sentences.");

        Assert.Contains("third person", text);
        Assert.Contains("\"Not on record.\"", text);
        Assert.Contains("- Compensation: \"Jordan is happy to discuss compensation directly.\"", text);
        Assert.EndsWith("Keep answers to three sentences.", text);
    }

    [Fact]
    public void Asks_for_as_many_follow_ups_as_the_settings_allow()
    {
        var knowledge = RecordQueriesTests.Knowledge();

        Assert.Contains("up to 2 short questions", ChatInstructions.For(knowledge, maxSuggestions: 2));
        Assert.Contains("one short question", ChatInstructions.For(knowledge, maxSuggestions: 1));
        Assert.DoesNotContain(ChatInstructions.SuggestionMarker, ChatInstructions.For(knowledge, maxSuggestions: 0));
    }

    [Fact]
    public void Splits_marked_follow_ups_from_the_answer()
    {
        var (answer, suggestions) = ChatInstructions.SplitSuggestions(
            "Jordan led the migration.\r\n\r\n>> What was migrated?\n>>Which tools?\n>> \n>> One more\n>> Too many", 3);

        Assert.Equal("Jordan led the migration.", answer);
        Assert.Equal(["What was migrated?", "Which tools?", "One more"], suggestions);
    }

    [Fact]
    public void An_answer_without_follow_ups_is_left_as_it_is()
    {
        var (answer, suggestions) = ChatInstructions.SplitSuggestions("Line one.\nLine two.", 3);

        Assert.Equal("Line one.\nLine two.", answer);
        Assert.Empty(suggestions);
    }

    [Fact]
    public void Conversation_ids_only_parse_in_their_own_form()
    {
        var id = ConversationId.New();

        Assert.True(ConversationId.TryParse(id.Value, out var parsed));
        Assert.Equal(id, parsed);
        Assert.False(ConversationId.TryParse("../../etc/passwd", out _));
        Assert.False(ConversationId.TryParse(null, out _));
    }
}
