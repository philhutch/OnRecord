using System.Text.Json;
using Microsoft.Extensions.AI;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Knowledge;
using ChatMessage = OnRecord.Application.Chat.ChatMessage;
using ChatOptions = OnRecord.Application.Chat.ChatOptions;
using ChatRole = OnRecord.Application.Chat.ChatRole;
using MeaiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using MeaiChatOptions = Microsoft.Extensions.AI.ChatOptions;
using MeaiChatRole = Microsoft.Extensions.AI.ChatRole;
using MeaiTextContent = Microsoft.Extensions.AI.TextContent;
using TextContent = OnRecord.Application.Chat.TextContent;
using ToolCallContent = OnRecord.Application.Chat.ToolCallContent;
using ToolResultContent = OnRecord.Application.Chat.ToolResultContent;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>Runs the Microsoft.Extensions.AI adapter against a stub IChatClient: no network, no API key.</summary>
public sealed class ChatClientChatModelTests
{
    private static readonly string ExampleFolder = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");

    private static ChatRequest Request(IReadOnlyList<ChatTool>? tools = null, params ChatMessage[] messages) => new(
        "Answer only from the tools.",
        messages,
        tools ?? [new ChatTool("find_evidence", "Looks up one skill.", JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { skill = new { type = "string", description = "One skill." } },
            required = new[] { "skill" },
            additionalProperties = false,
        }))]);

    [Fact]
    public async Task Reads_text_tool_calls_reasoning_and_usage()
    {
        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new TextReasoningContent("Let me check.") { ProtectedData = "sig-opaque-1" },
            new MeaiTextContent("Checking the record."),
            new FunctionCallContent("call_1", "find_evidence", new Dictionary<string, object?> { ["skill"] = "Azure SQL" }),
            new FunctionCallContent("call_2", "get_profile", null),
        ]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 150, OutputTokenCount = 24, CachedInputTokenCount = 100 },
        });

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { Model = "test-model", MaxOutputTokens = 512 });
        var reply = await model.CompleteAsync(Request(messages: [ChatMessage.User("Has Jordan used Azure SQL?")]));

        Assert.Equal(ChatStopReason.ToolCalls, reply.StopReason);
        Assert.Equal("Checking the record.", reply.Text);
        var reasoning = Assert.IsType<ProviderContent>(reply.Content[0]);
        Assert.Equal("meai.reasoning", reasoning.Kind);

        var calls = reply.ToolCalls.ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal("call_1", calls[0].Id);
        Assert.Equal("find_evidence", calls[0].Name);
        Assert.Equal("Azure SQL", calls[0].Arguments.GetProperty("skill").GetString());
        Assert.Equal("call_2", calls[1].Id);
        Assert.Equal(JsonValueKind.Object, calls[1].Arguments.ValueKind);

        Assert.Equal(new ChatUsage(150, 24), reply.Usage);
    }

    [Fact]
    public async Task Sends_model_instructions_max_tokens_and_non_invocable_function_declarations()
    {
        var knowledge = await new FileKnowledgeStore(ExampleFolder).LoadAsync();
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge);
        var stub = new StubChatClient();
        stub.Enqueue(TextReply("Done."));

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { Model = "test-model", MaxOutputTokens = 768 });
        await model.CompleteAsync(Request(toolbox.Tools, ChatMessage.User("Hi")));

        var (_, options) = Assert.Single(stub.Calls);
        Assert.NotNull(options);
        Assert.Equal("test-model", options!.ModelId);
        Assert.Equal(768, options.MaxOutputTokens);
        Assert.Equal("Answer only from the tools.", options.Instructions);
        Assert.Equal(ChatToolMode.Auto, options.ToolMode);
        Assert.True(options.AllowMultipleToolCalls);

        Assert.NotNull(options.Tools);
        Assert.Equal(toolbox.Tools.Count, options.Tools!.Count);
        Assert.All(options.Tools, tool =>
        {
            var decl = Assert.IsAssignableFrom<AIFunctionDeclaration>(tool);
            Assert.IsNotAssignableFrom<AIFunction>(tool);
            Assert.Equal(JsonValueKind.Object, decl.JsonSchema.ValueKind);
        });

        var findEvidence = options.Tools.OfType<AIFunctionDeclaration>().Single(t => t.Name == RecordToolText.FindEvidence);
        Assert.Equal(RecordToolText.FindEvidenceDescription, findEvidence.Description);
        Assert.Equal("skill", findEvidence.JsonSchema.GetProperty("required")[0].GetString());
    }

    [Fact]
    public async Task Sends_reasoning_tool_calls_and_tool_results_back_with_tool_role()
    {
        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new TextReasoningContent("Thinking...") { ProtectedData = "sig-2" },
            new FunctionCallContent("call_1", "find_evidence", new Dictionary<string, object?> { ["skill"] = "Azure SQL" }),
            new FunctionCallContent("call_2", "unknown_tool", new Dictionary<string, object?>()),
        ]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 20, OutputTokenCount = 10 },
        });
        stub.Enqueue(TextReply("Jordan used Azure SQL."));

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });
        var first = await model.CompleteAsync(Request(messages: [ChatMessage.User("Has Jordan used Azure SQL?")]));

        await model.CompleteAsync(Request(messages:
        [
            ChatMessage.User("Has Jordan used Azure SQL?"),
            new ChatMessage(ChatRole.Assistant, first.Content),
            new ChatMessage(ChatRole.User,
            [
                new ToolResultContent("call_1", "{\"status\":\"Evidenced\"}"),
                new ToolResultContent("call_2", "{\"error\":\"There is no tool named 'unknown_tool'.\"}", IsError: true),
            ]),
        ]));

        var (messages, options) = stub.Calls[1];
        Assert.Null(options!.ModelId);
        Assert.Equal(3, messages.Count);

        Assert.Equal(MeaiChatRole.User, messages[0].Role);
        Assert.Equal(MeaiChatRole.Assistant, messages[1].Role);
        var reasoning = Assert.IsType<TextReasoningContent>(messages[1].Contents[0]);
        Assert.Equal("Thinking...", reasoning.Text);
        Assert.Equal("sig-2", reasoning.ProtectedData);
        var sentCall = Assert.IsType<FunctionCallContent>(messages[1].Contents[1]);
        Assert.Equal("call_1", sentCall.CallId);
        Assert.Equal("find_evidence", sentCall.Name);
        Assert.Equal("Azure SQL", ((JsonElement)sentCall.Arguments!["skill"]!).GetString());

        Assert.Equal(MeaiChatRole.Tool, messages[2].Role);
        Assert.Equal(2, messages[2].Contents.Count);
        var okResult = Assert.IsType<FunctionResultContent>(messages[2].Contents[0]);
        Assert.Equal("call_1", okResult.CallId);
        Assert.Equal("{\"status\":\"Evidenced\"}", okResult.Result);
        Assert.Null(okResult.Exception);

        var errResult = Assert.IsType<FunctionResultContent>(messages[2].Contents[1]);
        Assert.Equal("call_2", errResult.CallId);
        Assert.Contains("unknown_tool", errResult.Result?.ToString());
        Assert.Null(errResult.Exception);
    }

    [Fact]
    public async Task Splits_mixed_user_text_and_tool_results_by_role()
    {
        var stub = new StubChatClient();
        stub.Enqueue(TextReply("Ok."));

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 256 });
        await model.CompleteAsync(Request(messages:
        [
            new ChatMessage(ChatRole.User,
            [
                new ToolResultContent("c1", "{\"ok\":true}"),
                new TextContent("Follow-up note"),
            ]),
        ]));

        var (messages, _) = Assert.Single(stub.Calls);
        Assert.Equal(2, messages.Count);
        Assert.Equal(MeaiChatRole.Tool, messages[0].Role);
        Assert.IsType<FunctionResultContent>(Assert.Single(messages[0].Contents));
        Assert.Equal(MeaiChatRole.User, messages[1].Role);
        Assert.Equal("Follow-up note", Assert.IsType<MeaiTextContent>(Assert.Single(messages[1].Contents)).Text);
    }

    [Fact]
    public async Task Maps_finish_reasons_and_prioritizes_length_over_partial_tool_calls()
    {
        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new FunctionCallContent("c_cut", "find_evidence", new Dictionary<string, object?> { ["skill"] = "Az" }),
        ]))
        {
            FinishReason = ChatFinishReason.Length,
            Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 512 },
        });
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, []))
        {
            FinishReason = ChatFinishReason.ContentFilter,
        });
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new FunctionCallContent("c_stop", "get_profile", new Dictionary<string, object?>()),
        ]))
        {
            FinishReason = ChatFinishReason.Stop,
        });
        stub.Enqueue(TextReply("All done."));

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });

        Assert.Equal(ChatStopReason.TooLong, (await model.CompleteAsync(Request(messages: [ChatMessage.User("1")]))).StopReason);
        Assert.Equal(ChatStopReason.Refused, (await model.CompleteAsync(Request(messages: [ChatMessage.User("2")]))).StopReason);
        Assert.Equal(ChatStopReason.ToolCalls, (await model.CompleteAsync(Request(messages: [ChatMessage.User("3")]))).StopReason);
        Assert.Equal(ChatStopReason.Finished, (await model.CompleteAsync(Request(messages: [ChatMessage.User("4")]))).StopReason);
    }

    [Fact]
    public void Rejects_bad_settings_when_created()
    {
        var stub = new StubChatClient();

        Assert.Throws<ArgumentNullException>(() => new ChatClientChatModel(null!, new ChatClientChatModelOptions()));
        Assert.Throws<ArgumentNullException>(() => new ChatClientChatModel(stub, null!));
        Assert.Throws<ArgumentException>(() => new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 0 }));
    }

    [Fact]
    public async Task Works_end_to_end_with_AnswerVisitorQuestion_and_jordan_sample()
    {
        var knowledge = await new FileKnowledgeStore(ExampleFolder).LoadAsync();
        var time = new ManualTime(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var guard = new InMemoryUsageGuard(new UsageLimits { QuestionsPerClientPerHour = 10, DailyTokenBudget = 50_000 }, time);
        var log = new InMemoryConversationLog(TimeSpan.FromDays(30), time);
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge);

        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new FunctionCallContent("c0", RecordToolText.CheckQuestion, new Dictionary<string, object?> { ["question"] = "Has Jordan used Azure SQL?" }),
            new FunctionCallContent("c1", RecordToolText.FindEvidence, new Dictionary<string, object?> { ["skill"] = "Azure SQL" }),
        ]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 120, OutputTokenCount = 25 },
        });
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new MeaiTextContent("Yes, Jordan led the order platform migration to Azure SQL.\n>> What did the migration involve?"),
        ]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 240, OutputTokenCount = 30 },
        });

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { Model = "test-model", MaxOutputTokens = 512 });
        var chat = new AnswerVisitorQuestion(model, toolbox, guard, log, knowledge, new ChatOptions(), time);

        var answer = await chat.AskAsync(new VisitorQuestion("Has Jordan used Azure SQL?", null, "visitor-1"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal("Yes, Jordan led the order platform migration to Azure SQL.", answer.Answer);
        Assert.Equal(["What did the migration involve?"], answer.Suggestions);
        Assert.Equal(2, stub.Calls.Count);

        var toolMessage = stub.Calls[1].Messages[^1];
        Assert.Equal(MeaiChatRole.Tool, toolMessage.Role);
        var evidenceResult = toolMessage.Contents.OfType<FunctionResultContent>().Single(r => r.CallId == "c1");
        Assert.Contains("migration", evidenceResult.Result?.ToString(), StringComparison.OrdinalIgnoreCase);

        // Reservation was settled to actual usage (120+25 + 240+30 = 415 tokens), leaving plenty of budget.
        var nextReservation = await guard.ReserveAsync(new UsageRequest("visitor-1", answer.ConversationId!.Value), 49_585);
        Assert.NotNull(nextReservation);
    }

    [Fact]
    public async Task Returns_too_long_answer_when_model_hits_max_output_tokens()
    {
        var knowledge = await new FileKnowledgeStore(ExampleFolder).LoadAsync();
        var time = new ManualTime(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var guard = new InMemoryUsageGuard(new UsageLimits { QuestionsPerClientPerHour = 10, DailyTokenBudget = 50_000 }, time);
        var log = new InMemoryConversationLog(TimeSpan.FromDays(30), time);
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge);

        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Jordan led")]))
        {
            FinishReason = ChatFinishReason.Length,
            Usage = new UsageDetails { InputTokenCount = 50, OutputTokenCount = 512 },
        });

        var options = new ChatOptions();
        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });
        var chat = new AnswerVisitorQuestion(model, toolbox, guard, log, knowledge, options, time);

        var answer = await chat.AskAsync(new VisitorQuestion("Tell me everything.", null, "visitor-1"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        Assert.Equal(options.TooLongAnswer, answer.Answer);
    }

    private static ChatResponse TextReply(string text) => new(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent(text)]))
    {
        FinishReason = ChatFinishReason.Stop,
        Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5 },
    };

    private sealed class StubChatClient : IChatClient
    {
        private readonly Queue<ChatResponse> _replies = new();

        public List<(IList<MeaiChatMessage> Messages, MeaiChatOptions? Options)> Calls { get; } = [];

        public void Enqueue(ChatResponse response) => _replies.Enqueue(response);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<MeaiChatMessage> messages,
            MeaiChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((messages.ToList(), options));
            return Task.FromResult(_replies.Dequeue());
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<MeaiChatMessage> messages,
            MeaiChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata)
                ? new ChatClientMetadata("stub-provider", defaultModelId: "stub-model")
                : null;

        public void Dispose()
        {
        }
    }
}
