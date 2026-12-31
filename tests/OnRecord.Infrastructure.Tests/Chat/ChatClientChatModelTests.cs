using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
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

        Assert.Equal(new ChatUsage(150, 24) { CacheReadTokens = 100 }, reply.Usage);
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
        Assert.NotNull(errResult.Exception);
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
            new FunctionCallContent("c0", RecordToolText.CheckQuestion, new Dictionary<string, object?> { ["question"] = "Has Jordan used Azure SQL?", ["visitorLanguage"] = "en" }),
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

    [Fact]
    public async Task Settles_full_reservation_when_provider_omits_usage()
    {
        var knowledge = await new FileKnowledgeStore(ExampleFolder).LoadAsync();
        var time = new ManualTime(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge);

        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Not on record.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = null,
        });

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });
        var direct = await model.CompleteAsync(Request(messages: [ChatMessage.User("Hi")]));
        Assert.False(direct.UsageReported);
        Assert.Equal(ChatUsage.None, direct.Usage);

        // Run through AnswerVisitorQuestion: when Usage is null, the full reservation must stay charged to the daily cap.
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Not on record.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = null,
        });

        const long budget = 20_000;
        var guard = new InMemoryUsageGuard(new UsageLimits { QuestionsPerClientPerHour = 10, DailyTokenBudget = budget }, time);
        var log = new InMemoryConversationLog(TimeSpan.FromDays(30), time);
        var chat = new AnswerVisitorQuestion(model, toolbox, guard, log, knowledge, new ChatOptions(), time);

        var answer = await chat.AskAsync(new VisitorQuestion("Has Jordan used COBOL?", null, "visitor-1"));

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);
        // If Usage = null had settled to 0, a full-budget reservation would succeed; instead it must be denied.
        var fullBudgetReservation = await guard.ReserveAsync(new UsageRequest("visitor-1", answer.ConversationId!.Value), budget);
        Assert.Null(fullBudgetReservation);
    }

    [Fact]
    public async Task Handles_total_only_and_empty_usage_details()
    {
        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("One.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { TotalTokenCount = 250, CachedInputTokenCount = 100, AdditionalCounts = new() { ["CacheCreationInputTokens"] = 30 } },
        });
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Two.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails(),
        });

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });

        var totalOnly = await model.CompleteAsync(Request(messages: [ChatMessage.User("1")]));
        Assert.True(totalOnly.UsageReported);
        Assert.Equal(new ChatUsage(250, 0) { CacheReadTokens = 100, CacheWriteTokens = 30 }, totalOnly.Usage);

        var empty = await model.CompleteAsync(Request(messages: [ChatMessage.User("2")]));
        Assert.False(empty.UsageReported);
        Assert.Equal(ChatUsage.None, empty.Usage);
    }

    [Fact]
    public async Task Counts_separate_reasoning_tokens_against_budget_without_double_counting()
    {
        var stub = new StubChatClient();
        // Gemini style: OutputTokenCount excludes ReasoningTokenCount, while TotalTokenCount includes it.
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Gemini reply.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20, ReasoningTokenCount = 300, TotalTokenCount = 420 },
        });
        // OpenAI / Anthropic style: OutputTokenCount already includes ReasoningTokenCount.
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("Already included.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 320, ReasoningTokenCount = 300, TotalTokenCount = 420 },
        });
        // Provider that reports ReasoningTokenCount without TotalTokenCount.
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant, [new MeaiTextContent("No total.")]))
        {
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20, ReasoningTokenCount = 300 },
        });

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });

        var gemini = await model.CompleteAsync(Request(messages: [ChatMessage.User("1")]));
        Assert.True(gemini.UsageReported);
        Assert.Equal(new ChatUsage(100, 320), gemini.Usage);
        Assert.Equal(420, gemini.Usage.Total);

        var included = await model.CompleteAsync(Request(messages: [ChatMessage.User("2")]));
        Assert.True(included.UsageReported);
        Assert.Equal(new ChatUsage(100, 320), included.Usage);
        Assert.Equal(420, included.Usage.Total);

        var noTotal = await model.CompleteAsync(Request(messages: [ChatMessage.User("3")]));
        Assert.True(noTotal.UsageReported);
        Assert.Equal(new ChatUsage(100, 320), noTotal.Usage);
        Assert.Equal(420, noTotal.Usage.Total);
    }

    [Fact]
    public async Task Generates_distinct_call_ids_when_provider_omits_them()
    {
        var stub = new StubChatClient();
        stub.Enqueue(new ChatResponse(new MeaiChatMessage(MeaiChatRole.Assistant,
        [
            new FunctionCallContent("", "check_question", new Dictionary<string, object?> { ["question"] = "Has Jordan used Azure SQL?" }),
            new FunctionCallContent("   ", "find_evidence", new Dictionary<string, object?> { ["skill"] = "Azure SQL" }),
        ]))
        {
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 50, OutputTokenCount = 15 },
        });
        stub.Enqueue(TextReply("Done."));

        var model = new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 });
        var first = await model.CompleteAsync(Request(messages: [ChatMessage.User("Has Jordan used Azure SQL?")]));

        var calls = first.ToolCalls.ToList();
        Assert.Equal(2, calls.Count);
        Assert.False(string.IsNullOrWhiteSpace(calls[0].Id));
        Assert.False(string.IsNullOrWhiteSpace(calls[1].Id));
        Assert.NotEqual(calls[0].Id, calls[1].Id);

        await model.CompleteAsync(Request(messages:
        [
            ChatMessage.User("Has Jordan used Azure SQL?"),
            new ChatMessage(ChatRole.Assistant, first.Content),
            new ChatMessage(ChatRole.User,
            [
                new ToolResultContent(calls[0].Id, "{\"candidates\":[]}"),
                new ToolResultContent(calls[1].Id, "{\"status\":\"Evidenced\"}"),
            ]),
        ]));

        var sentResults = stub.Calls[1].Messages[^1].Contents.OfType<FunctionResultContent>().ToList();
        Assert.Equal([calls[0].Id, calls[1].Id], sentResults.Select(r => r.CallId));
    }

    [Fact]
    public async Task Forwards_raw_representation_factory_and_tool_errors_through_anthropic_chat_client()
    {
        const string replyJson = """
            {
              "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
              "content": [ { "type": "text", "text": "Done." } ],
              "stop_reason": "end_turn", "stop_sequence": null,
              "usage": { "input_tokens": 40, "output_tokens": 10, "cache_read_input_tokens": 100, "cache_creation_input_tokens": 20 }
            }
            """;

        var handler = new StubHttpHandler(replyJson);
        using var httpClient = new HttpClient(handler);
        var anthropic = new AnthropicClient { ApiKey = "test-key", HttpClient = httpClient, MaxRetries = 0 };
        using var chatClient = anthropic.AsIChatClient("claude-opus-5-5");

        var model = new ChatClientChatModel(chatClient, new ChatClientChatModelOptions
        {
            Model = "claude-opus-5-5",
            MaxOutputTokens = 512,
            RawRepresentationFactory = request => AnthropicChatModel.CreateRawParams("claude-opus-5-5", 512, Effort.Low, request),
        });

        var reply = await model.CompleteAsync(Request(messages:
        [
            ChatMessage.User("Has Jordan used Azure SQL?"),
            new ChatMessage(ChatRole.Assistant, [new ToolCallContent("toolu_1", "unknown_tool", JsonSerializer.SerializeToElement(new { }))]),
            new ChatMessage(ChatRole.User, [new ToolResultContent("toolu_1", "{\"error\":\"Unknown tool.\"}", IsError: true)]),
        ]));

        Assert.Equal("Done.", reply.Text);
        Assert.Equal(new ChatUsage(160, 10) { CacheReadTokens = 100, CacheWriteTokens = 20 }, reply.Usage);

        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        Assert.Equal("ephemeral", root.GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("low", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.False(root.TryGetProperty("thinking", out _));

        var toolResultBlock = root.GetProperty("messages")[2].GetProperty("content")[0];
        Assert.Equal("tool_result", toolResultBlock.GetProperty("type").GetString());
        Assert.True(toolResultBlock.GetProperty("is_error").GetBoolean());
    }

    [Fact]
    public async Task A_request_can_have_its_own_output_limit_and_leave_out_the_cache()
    {
        const string replyJson = """
            {
              "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
              "content": [ { "type": "text", "text": "Done." } ],
              "stop_reason": "end_turn", "stop_sequence": null,
              "usage": { "input_tokens": 40, "output_tokens": 10 }
            }
            """;

        // Through Claude's own client, where the raw settings win over the common ones.
        var handler = new StubHttpHandler(replyJson);
        using var httpClient = new HttpClient(handler);
        using var claude = new AnthropicClient { ApiKey = "test-key", HttpClient = httpClient, MaxRetries = 0 }.AsIChatClient("claude-opus-5-5");
        var model = new ChatClientChatModel(claude, new ChatClientChatModelOptions
        {
            Model = "claude-opus-5-5",
            MaxOutputTokens = 512,
            RawRepresentationFactory = request => AnthropicChatModel.CreateRawParams("claude-opus-5-5", 512, null, request),
        });
        await model.CompleteAsync(Request(messages: [ChatMessage.User("Hi")]) with { MaxOutputTokens = 8000, Cache = false });

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal(8000, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.DoesNotContain("cache_control", handler.LastBody, StringComparison.Ordinal);

        // And through a client without raw settings, such as Gemini's.
        var stub = new StubChatClient();
        stub.Enqueue(TextReply("Done."));
        await new ChatClientChatModel(stub, new ChatClientChatModelOptions { MaxOutputTokens = 512 })
            .CompleteAsync(Request(messages: [ChatMessage.User("Hi")]) with { MaxOutputTokens = 8000 });
        Assert.Equal(8000, Assert.Single(stub.Calls).Options!.MaxOutputTokens);
    }

    private sealed class StubHttpHandler(string reply) : HttpMessageHandler
    {
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply, Encoding.UTF8, "application/json"),
            };
        }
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

        public object? GetService(System.Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata)
                ? new ChatClientMetadata("stub-provider", defaultModelId: "stub-model")
                : null;

        public void Dispose()
        {
        }
    }
}
