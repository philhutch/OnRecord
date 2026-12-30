using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>Runs the adapter against a stub HTTP handler: no network, no API key.</summary>
public class AnthropicChatModelTests
{
    private const string ToolUseReply = """
        {
          "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [
            { "type": "thinking", "thinking": "", "signature": "sig-1" },
            { "type": "text", "text": "Checking the record." },
            { "type": "tool_use", "id": "toolu_1", "name": "find_evidence", "input": { "skill": "Azure SQL" } }
          ],
          "stop_reason": "tool_use", "stop_sequence": null,
          "usage": { "input_tokens": 50, "output_tokens": 12, "cache_read_input_tokens": 100, "cache_creation_input_tokens": 20 }
        }
        """;

    private const string RefusalReply = """
        {
          "id": "msg_2", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [],
          "stop_reason": "refusal", "stop_sequence": null,
          "usage": { "input_tokens": 5, "output_tokens": 0 }
        }
        """;

    private const string MaxTokensReply = """
        {
          "id": "msg_3", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [ { "type": "text", "text": "Jordan led" } ],
          "stop_reason": "max_tokens", "stop_sequence": null,
          "usage": { "input_tokens": 5, "output_tokens": 512 }
        }
        """;

    private static (AnthropicChatModel Model, StubHandler Handler) Create(string reply, string? effort = null)
    {
        var handler = new StubHandler(reply);
        var client = new AnthropicClient { ApiKey = "test-key", HttpClient = new HttpClient(handler), MaxRetries = 0 };
        return (new AnthropicChatModel(client, new AnthropicChatModelOptions { Model = "claude-opus-5-5", MaxOutputTokens = 512, Effort = effort }), handler);
    }

    private static ChatRequest Request(params ChatMessage[] messages) => new(
        "Answer only from the tools.",
        messages,
        [new ChatTool("find_evidence", "Looks up one skill.", JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { skill = new { type = "string", description = "One skill." } },
            required = new[] { "skill" },
        }))]);

    [Fact]
    public async Task Reads_text_tool_calls_thinking_and_usage()
    {
        var (model, _) = Create(ToolUseReply);

        var reply = await model.CompleteAsync(Request(ChatMessage.User("Has Jordan used Azure SQL?")));

        Assert.Equal(ChatStopReason.ToolCalls, reply.StopReason);
        Assert.Equal("Checking the record.", reply.Text);
        var call = Assert.Single(reply.ToolCalls);
        Assert.Equal("toolu_1", call.Id);
        Assert.Equal("Azure SQL", call.Arguments.GetProperty("skill").GetString());
        Assert.IsType<ProviderContent>(reply.Content[0]);
        // Input counts every input token, cached or not; the cache reads and writes are kept apart too.
        Assert.Equal(new ChatUsage(170, 12) { CacheReadTokens = 100, CacheWriteTokens = 20 }, reply.Usage);
    }

    [Fact]
    public async Task Sends_the_model_instructions_tools_and_caching()
    {
        var (model, handler) = Create(ToolUseReply, effort: "low");

        await model.CompleteAsync(Request(ChatMessage.User("Hi")));

        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        Assert.Equal("claude-opus-5-5", root.GetProperty("model").GetString());
        Assert.Equal(512, root.GetProperty("max_tokens").GetInt32());
        Assert.Contains("Answer only from the tools.", root.GetProperty("system").ToString());
        Assert.Equal("ephemeral", root.GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("low", root.GetProperty("output_config").GetProperty("effort").GetString());
        var tool = Assert.Single(root.GetProperty("tools").EnumerateArray());
        Assert.Equal("find_evidence", tool.GetProperty("name").GetString());
        Assert.Equal("skill", tool.GetProperty("input_schema").GetProperty("required")[0].GetString());
    }

    [Fact]
    public async Task A_request_can_have_its_own_output_limit_and_leave_out_the_cache()
    {
        var (model, handler) = Create(ToolUseReply);

        await model.CompleteAsync(Request(ChatMessage.User("Hi")) with { MaxOutputTokens = 8000, Cache = false });

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal(8000, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.DoesNotContain("cache_control", handler.LastBody, StringComparison.Ordinal);
        Assert.Contains("Answer only from the tools.", body.RootElement.GetProperty("system").ToString());
    }

    [Fact]
    public async Task Sends_thinking_tool_calls_and_results_back_unchanged()
    {
        var (model, handler) = Create(ToolUseReply);
        var first = await model.CompleteAsync(Request(ChatMessage.User("Has Jordan used Azure SQL?")));

        await model.CompleteAsync(Request(
            ChatMessage.User("Has Jordan used Azure SQL?"),
            new ChatMessage(ChatRole.Assistant, first.Content),
            new ChatMessage(ChatRole.User, [new ToolResultContent("toolu_1", "{\"status\":\"Evidenced\"}")])));

        using var body = JsonDocument.Parse(handler.LastBody!);
        var messages = body.RootElement.GetProperty("messages");
        var assistant = messages[1].GetProperty("content");
        Assert.Equal("thinking", assistant[0].GetProperty("type").GetString());
        Assert.Equal("sig-1", assistant[0].GetProperty("signature").GetString());
        Assert.Equal("tool_use", assistant[2].GetProperty("type").GetString());
        Assert.Equal("Azure SQL", assistant[2].GetProperty("input").GetProperty("skill").GetString());
        var result = messages[2].GetProperty("content")[0];
        Assert.Equal("tool_result", result.GetProperty("type").GetString());
        Assert.Equal("toolu_1", result.GetProperty("tool_use_id").GetString());
    }

    [Fact]
    public async Task Reports_a_refusal()
    {
        var (model, _) = Create(RefusalReply);

        var reply = await model.CompleteAsync(Request(ChatMessage.User("Hi")));

        Assert.Equal(ChatStopReason.Refused, reply.StopReason);
        Assert.Equal("", reply.Text);
    }

    [Fact]
    public async Task Reports_an_answer_cut_off_by_the_output_limit()
    {
        var (model, _) = Create(MaxTokensReply);

        var reply = await model.CompleteAsync(Request(ChatMessage.User("Hi")));

        Assert.Equal(ChatStopReason.TooLong, reply.StopReason);
        Assert.Equal("Jordan led", reply.Text);
    }

    [Theory]
    [InlineData("loww", 2048)]
    [InlineData("", 0)]
    public void Rejects_bad_settings_when_it_is_created(string effort, int maxOutputTokens)
    {
        var client = new AnthropicClient { ApiKey = "test-key" };

        Assert.Throws<ArgumentException>(() => new AnthropicChatModel(
            client, new AnthropicChatModelOptions { Model = "claude-opus-5-5", Effort = effort, MaxOutputTokens = maxOutputTokens }));
    }

    [Fact]
    public void Needs_a_model_id()
    {
        var client = new AnthropicClient { ApiKey = "test-key" };

        Assert.Throws<ArgumentException>(() => new AnthropicChatModel(client, new AnthropicChatModelOptions()));
    }

    private sealed class StubHandler(string reply) : HttpMessageHandler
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
}
