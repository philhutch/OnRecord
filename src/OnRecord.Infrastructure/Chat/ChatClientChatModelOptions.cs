using OnRecord.Application.Chat;

namespace OnRecord.Infrastructure.Chat;

/// <summary>Settings for <see cref="ChatClientChatModel"/>.</summary>
public sealed class ChatClientChatModelOptions
{
    /// <summary>
    /// Optional model id override passed to <see cref="Microsoft.Extensions.AI.ChatOptions.ModelId"/>.
    /// Leave empty when the underlying <see cref="IChatClient"/> already carries a default model id.
    /// </summary>
    public string? Model { get; set; }

    /// <summary>Most tokens in one model reply.</summary>
    public int MaxOutputTokens { get; set; } = 4096;

    /// <summary>
    /// Optional provider-specific factory for <see cref="Microsoft.Extensions.AI.ChatOptions.RawRepresentationFactory"/>
    /// (for example, to pass Claude <c>cache_control</c> or <c>output_config.effort</c> without coupling this adapter to one SDK).
    /// It gets the request, because its <see cref="ChatRequest.Cache"/> and <see cref="ChatRequest.MaxOutputTokens"/> can differ from
    /// call to call, and what the factory sets wins over <see cref="Microsoft.Extensions.AI.ChatOptions"/>.
    /// </summary>
    public Func<ChatRequest, object?>? RawRepresentationFactory { get; set; }
}

