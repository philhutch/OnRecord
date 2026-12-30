using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>A language model that can call tools. Adapters translate to one provider's API.</summary>
public interface IChatModel
{
    /// <summary>
    /// The most output tokens one reply can use, so callers can reserve budget before a call. A request can set its own limit, which
    /// every adapter follows, along with <see cref="ChatRequest.Cache"/>.
    /// </summary>
    int MaxOutputTokens { get; }

    Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);
}
