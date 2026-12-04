using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;

namespace OnRecord.Application.Tests;

public class AnswerVisitorQuestionTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _options = new();

    private AnswerVisitorQuestion Chat(ScriptedModel model)
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return new AnswerVisitorQuestion(model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, _log, knowledge, _options);
    }

    private static VisitorQuestion Ask(string text, ConversationId? id = null) => new(text, id, "client-1");

    [Fact]
    public async Task Runs_the_lookup_tools_and_answers_from_their_results()
    {
        var model = new ScriptedModel(
            ScriptedModel.Call("c1", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes. Jordan used Azure SQL in the order platform migration at Contoso.\n>> What did the migration involve?\n>> Has Jordan used Kubernetes?"));

        var answer = await Chat(model).AskAsync(Ask("Has Jordan worked with Azure SQL?"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal("Yes. Jordan used Azure SQL in the order platform migration at Contoso.", answer.Answer);
        Assert.Equal(["What did the migration involve?", "Has Jordan used Kubernetes?"], answer.Suggestions);

        // The second request carries the tool call and its result, read from the record.
        var second = model.Requests[1].Messages;
        Assert.Equal(3, second.Count);
        var result = Assert.IsType<ToolResultContent>(Assert.Single(second[2].Content));
        Assert.Equal("c1", result.CallId);
        Assert.False(result.IsError);
        using var json = JsonDocument.Parse(result.Result);
        Assert.Equal("Evidenced", json.RootElement.GetProperty("status").GetString());
        Assert.Contains("migration", result.Result);
    }

    [Fact]
    public async Task Sends_the_record_rules_and_every_tool()
    {
        var model = new ScriptedModel(ScriptedModel.Say("Hello."));

        await Chat(model).AskAsync(Ask("Hi"));

        var request = Assert.Single(model.Requests);
        Assert.Contains("Jordan Sample", request.Instructions);
        Assert.Contains("check_question", request.Instructions);
        Assert.Contains("Compensation", request.Instructions);
        Assert.Equal(6, request.Tools.Count);
    }

    [Fact]
    public async Task Logs_each_turn_and_sends_earlier_turns_as_context()
    {
        var model = new ScriptedModel(
            ScriptedModel.Call("c1", "list_experience", new { }),
            ScriptedModel.Say("Jordan is a Senior Developer at Contoso."),
            ScriptedModel.Say("Before that, Jordan was a Developer at Fabrikam."));
        var chat = Chat(model);

        var first = await chat.AskAsync(Ask("Where does Jordan work?"));
        var second = await chat.AskAsync(Ask("And before that?", first.ConversationId));

        Assert.Equal(first.ConversationId, second.ConversationId);
        var conversation = _log.Conversations[first.ConversationId!.Value];
        Assert.Equal(["Where does Jordan work?", "And before that?"], conversation.Turns.Select(t => t.Question));
        Assert.Equal(["list_experience"], conversation.Turns[0].ToolsCalled);

        var context = model.Requests[2].Messages;
        Assert.Equal(["Where does Jordan work?", "Jordan is a Senior Developer at Contoso.", "And before that?"],
            context.Select(m => Assert.IsType<TextContent>(Assert.Single(m.Content)).Text));
    }

    [Fact]
    public async Task An_unknown_conversation_id_starts_a_new_chat()
    {
        var stale = ConversationId.New();
        var answer = await Chat(new ScriptedModel(ScriptedModel.Say("Hello."))).AskAsync(Ask("Hi", stale));

        Assert.NotEqual(stale, answer.ConversationId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Rejects_a_blank_question_without_calling_the_model(string text)
    {
        var model = new ScriptedModel();

        var answer = await Chat(model).AskAsync(Ask(text));

        Assert.Equal(ChatOutcome.Rejected, answer.Outcome);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Rejects_a_question_that_is_too_long()
    {
        _options.MaxQuestionLength = 10;
        var model = new ScriptedModel();

        var answer = await Chat(model).AskAsync(Ask("This question is far too long."));

        Assert.Equal(ChatOutcome.Rejected, answer.Outcome);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Stops_when_the_usage_guard_says_no()
    {
        _guard.Allow = false;
        var model = new ScriptedModel();

        var answer = await Chat(model).AskAsync(Ask("Hi"));

        Assert.Equal(ChatOutcome.LimitReached, answer.Outcome);
        Assert.Equal(_options.LimitReachedAnswer, answer.Answer);
        Assert.Null(answer.ConversationId); // never hand back an id that isn't in the log
        Assert.Empty(model.Requests);
        Assert.Empty(_log.Conversations);
    }

    [Fact]
    public void Rejects_settings_out_of_range()
    {
        _options.MaxToolRounds = 0;

        Assert.Throws<ArgumentOutOfRangeException>(() => Chat(new ScriptedModel()));
    }

    [Fact]
    public async Task Records_no_spend_when_the_first_model_call_fails()
    {
        var chat = Chat(new ScriptedModel()); // no replies: the first call throws

        await Assert.ThrowsAnyAsync<Exception>(() => chat.AskAsync(Ask("Hi")));

        Assert.Equal(0, _guard.RecordCalls);
    }

    [Fact]
    public async Task Stops_when_the_conversation_has_too_many_turns()
    {
        _options.MaxTurnsPerConversation = 1;
        var model = new ScriptedModel(ScriptedModel.Say("One."));
        var chat = Chat(model);

        var first = await chat.AskAsync(Ask("First?"));
        var second = await chat.AskAsync(Ask("Second?", first.ConversationId));

        Assert.Equal(ChatOutcome.LimitReached, second.Outcome);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Gives_the_unknown_answer_when_the_model_keeps_calling_tools()
    {
        _options.MaxToolRounds = 2;
        var model = new ScriptedModel(
            ScriptedModel.Call("c1", "get_profile", new { }),
            ScriptedModel.Call("c2", "get_profile", new { }));

        var answer = await Chat(model).AskAsync(Ask("Tell me everything"));

        Assert.Equal("Not on record.", answer.Answer);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task Gives_the_unknown_answer_when_the_model_declines()
    {
        var model = new ScriptedModel(new ChatModelReply([new TextContent("partial")], ChatStopReason.Refused, new ChatUsage(10, 1)));

        var answer = await Chat(model).AskAsync(Ask("Something odd"));

        Assert.Equal("Not on record.", answer.Answer);
    }

    [Fact]
    public async Task Records_the_spend_of_every_model_call()
    {
        var model = new ScriptedModel(
            ScriptedModel.Call("c1", "get_profile", new { }),
            ScriptedModel.Say("Done."));

        await Chat(model).AskAsync(Ask("Who is Jordan?"));

        Assert.Equal(new ChatUsage(200, 30), _guard.Recorded);
    }

    [Fact]
    public async Task Answers_every_tool_call_of_a_round_in_one_message()
    {
        var model = new ScriptedModel(
            new ChatModelReply(
                [
                    new TextContent("Checking."),
                    new ToolCallContent("a", "check_question", JsonSerializer.SerializeToElement(new { question = "pay?" })),
                    new ToolCallContent("b", "get_profile", JsonSerializer.SerializeToElement(new { })),
                ],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            ScriptedModel.Say("Jordan is happy to discuss compensation directly."));

        await Chat(model).AskAsync(Ask("What's Jordan's pay?"));

        var results = model.Requests[1].Messages[^1].Content.Cast<ToolResultContent>().ToList();
        Assert.Equal(["a", "b"], results.Select(r => r.CallId));
    }
}
