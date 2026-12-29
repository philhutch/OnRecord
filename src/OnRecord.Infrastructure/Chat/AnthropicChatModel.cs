using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using ChatMessage = OnRecord.Application.Chat.ChatMessage;

namespace OnRecord.Infrastructure.Chat;

/// <summary><see cref="IChatModel"/> on the Claude Messages API, through the official Anthropic SDK.</summary>
public sealed class AnthropicChatModel : IChatModel
{
    private const string ThinkingKind = "anthropic.thinking";
    private const string RedactedThinkingKind = "anthropic.redacted_thinking";

    private readonly AnthropicClient _client;
    private readonly AnthropicChatModelOptions _options;
    private readonly Effort? _effort;

    public AnthropicChatModel(AnthropicClient client, AnthropicChatModelOptions options)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.Model))
        {
            throw new ArgumentException("Set the model id.", nameof(options));
        }

        if (options.MaxOutputTokens < 1)
        {
            throw new ArgumentException("MaxOutputTokens must be at least 1.", nameof(options));
        }

        // Parsed now, so a mistyped setting stops the host at startup rather than failing every question.
        _effort = string.IsNullOrWhiteSpace(options.Effort) ? null : ParseEffort(options.Effort);
    }

    public int MaxOutputTokens => _options.MaxOutputTokens;

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = await _client.Messages.Create(ToParams(request), cancellationToken).ConfigureAwait(false);
        return FromMessage(message);
    }

    internal MessageCreateParams ToParams(ChatRequest request)
    {
        var parameters = new MessageCreateParams
        {
            Model = _options.Model,
            MaxTokens = _options.MaxOutputTokens,
            System = request.Instructions,
            Messages = request.Messages.Select(ToMessageParam).ToList(),
            Tools = request.Tools.Select(t => (ToolUnion)ToTool(t)).ToList(),
        };

        if (_options.Cache)
        {
            // The instructions and tools are the same on every call, so cache them.
            parameters = parameters with { CacheControl = new CacheControlEphemeral() };
        }

        if (_effort is { } effort)
        {
            parameters = parameters with { OutputConfig = new OutputConfig { Effort = effort } };
        }

        return parameters;
    }

    internal static ChatModelReply FromMessage(Message message)
    {
        var content = new List<ChatContent>();
        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var text))
            {
                content.Add(new TextContent(text.Text));
            }
            else if (block.TryPickToolUse(out var toolUse))
            {
                content.Add(new ToolCallContent(toolUse.ID, toolUse.Name, JsonSerializer.SerializeToElement(toolUse.Input)));
            }
            else if (block.TryPickThinking(out var thinking))
            {
                content.Add(new ProviderContent(ThinkingKind, JsonSerializer.Serialize(new ThinkingData(thinking.Thinking, thinking.Signature))));
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                content.Add(new ProviderContent(RedactedThinkingKind, redacted.Data));
            }
        }

        var stop = message.StopReason?.Value() switch
        {
            StopReason.ToolUse => ChatStopReason.ToolCalls,
            StopReason.MaxTokens => ChatStopReason.TooLong,
            StopReason.Refusal => ChatStopReason.Refused,
            _ => ChatStopReason.Finished,
        };

        var usage = message.Usage;
        var cacheRead = usage.CacheReadInputTokens ?? 0;
        var cacheWrite = usage.CacheCreationInputTokens ?? 0;
        var input = usage.InputTokens + cacheWrite + cacheRead;
        return new ChatModelReply(content, stop, new ChatUsage(input, usage.OutputTokens)
        {
            CacheReadTokens = cacheRead,
            CacheWriteTokens = cacheWrite,
        });
    }

    private static MessageParam ToMessageParam(ChatMessage message)
    {
        var blocks = message.Content.Select(ToBlock).ToList();
        return message.Role == ChatRole.User
            ? new UserMessageParam { Content = blocks }
            : new AssistantMessageParam { Content = blocks };
    }

    private static ContentBlockParam ToBlock(ChatContent content) => content switch
    {
        TextContent text => new TextBlockParam { Text = text.Text },
        ToolCallContent call => new ToolUseBlockParam
        {
            ID = call.Id,
            Name = call.Name,
            Input = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(call.Arguments.GetRawText()) ?? [],
        },
        ToolResultContent result => new ToolResultBlockParam { ToolUseID = result.CallId, Content = result.Result, IsError = result.IsError },
        ProviderContent { Kind: ThinkingKind } p => ToThinking(p.Data),
        ProviderContent { Kind: RedactedThinkingKind } p => new RedactedThinkingBlockParam { Data = p.Data },
        _ => throw new NotSupportedException($"Can't send {content.GetType().Name} to the Claude API."),
    };

    private static ThinkingBlockParam ToThinking(string data)
    {
        var thinking = JsonSerializer.Deserialize<ThinkingData>(data) ?? throw new InvalidOperationException("Bad thinking block.");
        return new ThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature };
    }

    private static Tool ToTool(ChatTool tool)
    {
        var schema = tool.InputSchema;
        var properties = schema.TryGetProperty("properties", out var p)
            ? p.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone())
            : [];
        var required = schema.TryGetProperty("required", out var r)
            ? r.EnumerateArray().Select(x => x.GetString()!).ToList()
            : [];
        return new Tool
        {
            Name = tool.Name,
            Description = tool.Description,
            InputSchema = new InputSchema { Properties = properties, Required = required },
        };
    }

    public static MessageCreateParams CreateRawParams(string model, int maxOutputTokens, Effort? effort = null)
    {
        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = maxOutputTokens,
            Messages = [],
            CacheControl = new CacheControlEphemeral(),
        };

        return effort is { } level
            ? parameters with { OutputConfig = new OutputConfig { Effort = level } }
            : parameters;
    }

    public static Effort ParseEffort(string effort) => effort.Trim().ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => throw new ArgumentException($"Unknown effort level '{effort}'. Use low, medium, high, xhigh or max."),
    };

    private sealed record ThinkingData(string Thinking, string Signature);
}
