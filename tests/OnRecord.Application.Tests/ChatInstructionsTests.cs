using OnRecord.Application.Chat;
using OnRecord.Application.Tools;

namespace OnRecord.Application.Tests;

public class ChatInstructionsTests
{
    [Fact]
    public void Lists_declined_topics_and_adds_the_owners_own_rules_last()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge(), "Keep answers to three sentences.");

        Assert.Contains("third person", text);
        Assert.Contains("list_skills", text);
        Assert.Contains("\"Not on record.\"", text);
        Assert.Contains("- Compensation: \"Jordan is happy to discuss compensation directly.\"", text);
        Assert.EndsWith("Keep answers to three sentences.", text);
    }

    [Fact]
    public void Keeps_answers_on_the_question_asked()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("a shared keyword isn't enough", text);
        Assert.Contains("list_experience for an employer or role", text);
        Assert.Contains("A declinedTopic still applies", text);
        Assert.Contains("Answer the question that was asked in the first sentence.", text);
    }

    [Fact]
    public void Talks_about_the_person_directly_instead_of_quoting_the_record()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("Talk about Jordan", text);
        Assert.Contains("don't write \"the record says\"", text);
        Assert.Contains("say so plainly in the answer next to what is known", text);
    }

    [Fact]
    public void Leads_with_the_closest_work_when_a_skill_is_not_on_record()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("look through list_skills for the closest one", text);
        Assert.Contains("rather than [what was asked about]", text);
        Assert.Contains("never say or imply that Jordan", text);
        Assert.Contains("If nothing is close, give the not-on-record reply instead.", text);
    }

    [Fact]
    public void Treats_other_words_for_the_same_work_as_a_direct_match()
    {
        var text = RelatedWorkText.AnswerInstructions("Jordan");

        Assert.Contains("Related, the same work in other words: the first sentence is \"Yes. At [employer], Jordan", text);
        Assert.Contains("all name the same thing", text);
        Assert.Contains("the first sentence is \"Jordan has worked with [the close skill] rather than", text);
    }

    [Fact]
    public void Asks_for_project_detail_only_when_the_close_skill_has_a_project()
    {
        var text = RelatedWorkText.AnswerInstructions("Jordan");

        Assert.Contains("When find_evidence is Evidenced, the second sentence starts with the work itself", text);
        Assert.Contains("The full stop comes right after how much, and the answer ends there, even if the note goes on", text);
        Assert.Contains("When it is ListedWithoutEvidence, the answer is \"Yes.\" and one sentence that says in plain words how much", text);
    }

    [Theory]
    [InlineData("Okta")]
    [InlineData("Nomad")]
    [InlineData("Kubernetes")]
    [InlineData("guiding")]
    [InlineData("mentor")]
    [InlineData("OpenID")]
    [InlineData("Postgre")]
    [InlineData("SQL Server")]
    [InlineData("Kafka")]
    [InlineData("French")]
    public void The_closest_work_rules_do_not_give_away_the_eval_cases(string term) =>
        Assert.DoesNotContain(term, RelatedWorkText.AnswerInstructions("Jordan"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Keeps_project_dates_apart_from_when_the_person_left_the_employer()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("A project's start and end months are when", text);
        Assert.Contains("take those dates only from the role's period", text);
        Assert.Contains("Never give a project's end month as the month", text);
        Assert.Contains("A role can also end in a promotion", text);
        Assert.Contains("only when no later role at that employer follows", text);
    }

    [Fact]
    public void Allows_light_markdown_that_the_chat_page_renders()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("Write a short answer as plain sentences.", text);
        Assert.Contains("\"1. \" for steps in order", text);
        Assert.Contains("a \"### \" heading", text);
        Assert.Contains("Don't use tables, links, code or other Markdown.", text);
    }

    [Fact]
    public void Asks_for_a_bold_label_on_each_point_of_a_longer_answer()
    {
        var text = ChatInstructions.For(RecordQueriesTests.Knowledge());

        Assert.Contains("three or more separate points", text);
        Assert.Contains("\"- **Label:** the point\"", text);
        Assert.Contains("it never adds a claim", text);
        Assert.Contains("doesn't make the answer longer", text);
        Assert.Contains("Write one or two points as sentences instead.", text);
        Assert.Contains("Use bold only for these labels.", text);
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

    [Theory]
    [InlineData("Write to jordan.sample@example.com today", "Write to [email] today")]
    [InlineData("Call 604-555-0199 or +44 20 7946 0958", "Call [phone] or [phone]")]
    [InlineData("From 2018 to 2023, about 100+ clients and 15 modules", "From 2018 to 2023, about 100+ clients and 15 modules")]
    [InlineData("Order 2023-08-31", "Order 2023-08-31")]
    [InlineData("At Contoso 2020-2025, then 2018 - 2020", "At Contoso 2020-2025, then 2018 - 2020")]
    [InlineData("At Contoso 2020\u20132025", "At Contoso 2020\u20132025")]
    [InlineData("Call 202\u2011555\u20110100 or 604\u2013555\u20130199", "Call [phone] or [phone]")]
    [InlineData("Call +1\u00A0202\u00A0555\u00A00100", "Call [phone]")]
    public void Redacts_only_emails_and_phone_numbers(string text, string expected) =>
        Assert.Equal(expected, TranscriptRedactor.Redact(text));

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
