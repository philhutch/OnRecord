namespace OnRecord.Infrastructure.Chat;

/// <summary>Settings for <see cref="AnthropicChatModel"/>. The API key comes from the host's configuration or ANTHROPIC_API_KEY.</summary>
public sealed class AnthropicChatModelOptions
{
    /// <summary>The model id, such as <c>claude-opus-5-5</c>. Required: the owner picks the model that fits their budget.</summary>
    public string Model { get; set; } = "";

    /// <summary>Most tokens in one model reply.</summary>
    public int MaxOutputTokens { get; set; } = 4096;

    /// <summary>Optional effort level (low, medium, high, xhigh, max). Leave empty for the model's default.</summary>
    public string? Effort { get; set; }

    /// <summary>Ask the provider to keep the prompt in a cache. Off for a call whose prompt nobody sends again.</summary>
    public bool Cache { get; set; } = true;
}
