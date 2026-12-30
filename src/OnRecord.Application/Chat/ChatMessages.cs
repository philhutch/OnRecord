using System.Text.Json;

namespace OnRecord.Application.Chat;

/// <summary>Who wrote a message in a conversation with the model.</summary>
public enum ChatRole
{
    User,
    Assistant,
}

/// <summary>One block of a message. The model adapter maps these to and from its provider's format.</summary>
public abstract record ChatContent;

public sealed record TextContent(string Text) : ChatContent;

/// <summary>The model asks for a tool to be run. <see cref="Arguments"/> is a JSON object.</summary>
public sealed record ToolCallContent(string Id, string Name, JsonElement Arguments) : ChatContent;

/// <summary>The answer to a <see cref="ToolCallContent"/>, as JSON text.</summary>
public sealed record ToolResultContent(string CallId, string Result, bool IsError = false) : ChatContent;

/// <summary>
/// A provider-specific block, such as a signed reasoning block, that must go back to the model unchanged.
/// Only the adapter that produced it reads <see cref="Data"/>.
/// </summary>
public sealed record ProviderContent(string Kind, string Data) : ChatContent;

public sealed record ChatMessage(ChatRole Role, IReadOnlyList<ChatContent> Content)
{
    public static ChatMessage User(string text) => new(ChatRole.User, [new TextContent(text)]);

    public static ChatMessage Assistant(string text) => new(ChatRole.Assistant, [new TextContent(text)]);
}

/// <summary>A tool the model may call. <see cref="InputSchema"/> is a JSON Schema object.</summary>
public sealed record ChatTool(string Name, string Description, JsonElement InputSchema);

public sealed record ChatRequest(string Instructions, IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatTool> Tools)
{
    /// <summary>The most output tokens for this reply. Null means the model's own <see cref="Ports.IChatModel.MaxOutputTokens"/>.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>
    /// Whether the provider is asked to keep a copy of the request, which makes the next one with the same start cheaper. Writing the copy
    /// costs extra, so a request that rarely has a next one within minutes leaves it out.
    /// </summary>
    public bool Cache { get; init; } = true;
}

public enum ChatStopReason
{
    /// <summary>The model finished its answer.</summary>
    Finished,

    /// <summary>The model wants tool results before it goes on.</summary>
    ToolCalls,

    /// <summary>The answer hit the output limit.</summary>
    TooLong,

    /// <summary>The provider declined to answer.</summary>
    Refused,
}

public sealed record ChatUsage(long InputTokens, long OutputTokens)
{
    public static ChatUsage None { get; } = new(0, 0);

    /// <summary>Of <see cref="InputTokens"/>, how many were read from the provider's prompt cache. 0 when not reported.</summary>
    public long CacheReadTokens { get; init; }

    /// <summary>Of <see cref="InputTokens"/>, how many were written to the provider's prompt cache. 0 when not reported.</summary>
    public long CacheWriteTokens { get; init; }

    public long Total => InputTokens + OutputTokens;

    public static ChatUsage operator +(ChatUsage a, ChatUsage b) =>
        new(a.InputTokens + b.InputTokens, a.OutputTokens + b.OutputTokens)
        {
            CacheReadTokens = a.CacheReadTokens + b.CacheReadTokens,
            CacheWriteTokens = a.CacheWriteTokens + b.CacheWriteTokens,
        };
}

public sealed record ChatModelReply(
    IReadOnlyList<ChatContent> Content,
    ChatStopReason StopReason,
    ChatUsage Usage,
    bool UsageReported = true)
{
    public IEnumerable<ToolCallContent> ToolCalls => Content.OfType<ToolCallContent>();

    public string Text => string.Join("\n\n", Content.OfType<TextContent>().Select(t => t.Text.Trim()).Where(t => t.Length > 0));
}
