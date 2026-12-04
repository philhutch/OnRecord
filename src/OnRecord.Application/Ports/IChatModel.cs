using OnRecord.Application.Chat;

namespace OnRecord.Application.Ports;

/// <summary>A language model that can call tools. Adapters translate to one provider's API.</summary>
public interface IChatModel
{
    Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default);
}
