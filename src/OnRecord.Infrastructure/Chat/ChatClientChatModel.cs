using System.Text.Json;
using Microsoft.Extensions.AI;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using ChatMessage = OnRecord.Application.Chat.ChatMessage;
using ChatRole = OnRecord.Application.Chat.ChatRole;
using MeaiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using MeaiChatOptions = Microsoft.Extensions.AI.ChatOptions;
using MeaiChatRole = Microsoft.Extensions.AI.ChatRole;
using MeaiTextContent = Microsoft.Extensions.AI.TextContent;
using TextContent = OnRecord.Application.Chat.TextContent;
using ToolCallContent = OnRecord.Application.Chat.ToolCallContent;
using ToolResultContent = OnRecord.Application.Chat.ToolResultContent;

namespace OnRecord.Infrastructure.Chat;

/// <summary>
/// <see cref="IChatModel"/> adapter backed by <see cref="IChatClient"/> from <c>Microsoft.Extensions.AI</c>.
/// Translates one model round at a time so <see cref="AnswerVisitorQuestion"/> keeps full control over
/// token reservations, <c>EvidenceCheck</c>, tool execution and <c>MaxToolRounds</c>.
/// </summary>
public sealed class ChatClientChatModel : IChatModel
{
    internal const string ReasoningKind = "meai.reasoning";

    private static readonly JsonElement EmptyArguments = JsonSerializer.SerializeToElement(new Dictionary<string, object?>());

    private readonly IChatClient _client;
    private readonly ChatClientChatModelOptions _options;

    public ChatClientChatModel(IChatClient client, ChatClientChatModelOptions options)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.MaxOutputTokens < 1)
        {
            throw new ArgumentException("MaxOutputTokens must be at least 1.", nameof(options));
        }
    }

    public int MaxOutputTokens => _options.MaxOutputTokens;

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (messages, options) = ToClientRequest(request);
        var response = await _client.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        return FromResponse(response);
    }

    internal (IList<MeaiChatMessage> Messages, MeaiChatOptions Options) ToClientRequest(ChatRequest request)
    {
        var messages = new List<MeaiChatMessage>(request.Messages.Count);
        foreach (var message in request.Messages)
        {
            AppendMessages(messages, message);
        }

        var options = new MeaiChatOptions
        {
            ModelId = string.IsNullOrWhiteSpace(_options.Model) ? null : _options.Model,
            MaxOutputTokens = request.MaxOutputTokens ?? _options.MaxOutputTokens,
            Instructions = string.IsNullOrWhiteSpace(request.Instructions) ? null : request.Instructions,
            ToolMode = ChatToolMode.Auto,
            AllowMultipleToolCalls = true,
            Tools = request.Tools.Count > 0 ? request.Tools.Select(ToTool).ToList<AITool>() : null,
            RawRepresentationFactory = _options.RawRepresentationFactory is { } raw ? _ => raw(request) : null,
        };

        return (messages, options);
    }

    internal static ChatModelReply FromResponse(ChatResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var content = new List<ChatContent>();
        foreach (var message in response.Messages)
        {
            foreach (var item in message.Contents)
            {
                switch (item)
                {
                    case MeaiTextContent text when !string.IsNullOrEmpty(text.Text):
                        content.Add(new TextContent(text.Text));
                        break;
                    case FunctionCallContent call:
                        // Some providers (such as Gemini) may omit tool call ids. Generate a unique id so parallel
                        // tool calls in one round stay distinguishable when their results are sent back.
                        var callId = string.IsNullOrWhiteSpace(call.CallId)
                            ? $"call_{Guid.NewGuid():N}"
                            : call.CallId;
                        content.Add(new ToolCallContent(callId, call.Name, SerializeArguments(call.Arguments)));
                        break;
                    case TextReasoningContent reasoning when !string.IsNullOrEmpty(reasoning.Text) || !string.IsNullOrEmpty(reasoning.ProtectedData):
                        content.Add(new ProviderContent(
                            ReasoningKind,
                            JsonSerializer.Serialize(new ReasoningData(reasoning.Text, reasoning.ProtectedData))));
                        break;
                }
            }
        }

        var hasToolCalls = content.OfType<ToolCallContent>().Any();
        var stop = MapStopReason(response.FinishReason, hasToolCalls);
        var (usage, usageReported) = MapUsage(response.Usage);

        return new ChatModelReply(content, stop, usage, usageReported);
    }

    private static (ChatUsage Usage, bool Reported) MapUsage(UsageDetails? details)
    {
        if (details is null)
        {
            return (ChatUsage.None, false);
        }

        var total = Math.Max(0, details.TotalTokenCount ?? 0);
        // CachedInputTokenCount is the cache reads. MEAI has no common field for cache writes, so read
        // AdditionalCounts["CacheCreationInputTokens"] when a provider (such as Anthropic) supplies it.
        var cacheRead = Math.Max(0, details.CachedInputTokenCount ?? 0);
        var cacheWrite = details.AdditionalCounts?.TryGetValue("CacheCreationInputTokens", out var rawCacheWrite) == true
            ? Math.Max(0, rawCacheWrite)
            : 0;
        if (details.InputTokenCount is not null || details.OutputTokenCount is not null)
        {
            var input = Math.Max(0, details.InputTokenCount ?? 0);
            var output = Math.Max(0, details.OutputTokenCount ?? 0);
            // Some providers (such as Google.GenAI) report thinking tokens in ReasoningTokenCount separately from
            // OutputTokenCount while including them in TotalTokenCount. Include any uncounted remainder in output
            // so DailyTokenBudget settles against full billed usage without double-counting providers whose
            // OutputTokenCount already includes ReasoningTokenCount.
            if (total > input + output)
            {
                output += total - (input + output);
            }
            else if (details.TotalTokenCount is null && details.ReasoningTokenCount is > 0)
            {
                output += details.ReasoningTokenCount.Value;
            }

            return (new ChatUsage(input, output) { CacheReadTokens = cacheRead, CacheWriteTokens = cacheWrite }, true);
        }

        if (total > 0)
        {
            return (new ChatUsage(total, 0) { CacheReadTokens = cacheRead, CacheWriteTokens = cacheWrite }, true);
        }

        return (ChatUsage.None, false);
    }

    private static void AppendMessages(List<MeaiChatMessage> destination, ChatMessage message)
    {
        if (message.Role == ChatRole.Assistant)
        {
            var contents = message.Content.Select(ToContent).ToList();
            destination.Add(new MeaiChatMessage(MeaiChatRole.Assistant, contents));
            return;
        }

        // AnswerVisitorQuestion places ToolResultContent blocks in a ChatRole.User message; Microsoft.Extensions.AI
        // expects FunctionResultContent in ChatRole.Tool messages. Group contiguous items by role so parallel tool
        // results stay in a single ChatRole.Tool message.
        MeaiChatRole? currentRole = null;
        List<AIContent>? batch = null;
        foreach (var block in message.Content)
        {
            var role = block is ToolResultContent ? MeaiChatRole.Tool : MeaiChatRole.User;
            if (currentRole != role)
            {
                if (batch is not null && currentRole is { } previous)
                {
                    destination.Add(new MeaiChatMessage(previous, batch));
                }

                currentRole = role;
                batch = [];
            }

            batch!.Add(ToContent(block));
        }

        if (batch is not null && currentRole is { } last)
        {
            destination.Add(new MeaiChatMessage(last, batch));
        }
    }

    private static AIContent ToContent(ChatContent content) => content switch
    {
        TextContent text => new MeaiTextContent(text.Text),
        ToolCallContent call => new FunctionCallContent(call.Id, call.Name, ToArguments(call.Arguments)),
        // Setting Exception lets providers that inspect it (such as Anthropic) mark is_error: true; providers that
        // ignore Exception (such as Google.GenAI) still receive the self-explanatory {"error":"..."} JSON in Result.
        ToolResultContent result => new FunctionResultContent(result.CallId, result.Result)
        {
            Exception = result.IsError ? new InvalidOperationException("The tool call failed; see the result for details.") : null,
        },
        ProviderContent { Kind: ReasoningKind } p => ToReasoning(p.Data),
        _ => throw new NotSupportedException($"Can't send {content.GetType().Name} through an IChatClient adapter."),
    };

    private static TextReasoningContent ToReasoning(string data)
    {
        var reasoning = JsonSerializer.Deserialize<ReasoningData>(data)
            ?? throw new InvalidOperationException("Bad reasoning block.");
        return new TextReasoningContent(reasoning.Text) { ProtectedData = reasoning.ProtectedData };
    }

    private static IDictionary<string, object?> ToArguments(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, object?>();
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            result[property.Name] = property.Value.Clone();
        }

        return result;
    }

    private static JsonElement SerializeArguments(IDictionary<string, object?>? arguments) =>
        arguments is null || arguments.Count == 0
            ? EmptyArguments.Clone()
            : JsonSerializer.SerializeToElement(arguments);

    private static AIFunctionDeclaration ToTool(ChatTool tool) =>
        AIFunctionFactory.CreateDeclaration(tool.Name, tool.Description, tool.InputSchema);

    private static ChatStopReason MapStopReason(ChatFinishReason? finishReason, bool hasToolCalls)
    {
        if (finishReason == ChatFinishReason.Length)
        {
            return ChatStopReason.TooLong;
        }

        if (finishReason == ChatFinishReason.ContentFilter)
        {
            return ChatStopReason.Refused;
        }

        if (finishReason == ChatFinishReason.ToolCalls || hasToolCalls)
        {
            return ChatStopReason.ToolCalls;
        }

        return ChatStopReason.Finished;
    }

    private sealed record ReasoningData(string? Text, string? ProtectedData);
}
