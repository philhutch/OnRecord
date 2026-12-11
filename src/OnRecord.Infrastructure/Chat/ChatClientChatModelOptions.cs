namespace OnRecord.Infrastructure.Chat;

/// <summary>Settings for <see cref="ChatClientChatModel"/>.</summary>
public sealed class ChatClientChatModelOptions
{
    /// <summary>
    /// Optional model id override passed to <see cref="Microsoft.Extensions.AI.ChatOptions.ModelId"/>.
    /// Leave empty when the underlying <see cref="Microsoft.Extensions.AI.IChatClient"/> already carries a default model id.
    /// </summary>
    public string? Model { get; set; }

    /// <summary>Most tokens in one model reply.</summary>
    public int MaxOutputTokens { get; set; } = 2048;
}

