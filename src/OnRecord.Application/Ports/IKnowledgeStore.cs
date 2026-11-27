using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Ports;

/// <summary>Loads the knowledge base. Implementations must return only validated, public-safe content.</summary>
public interface IKnowledgeStore
{
    Task<KnowledgeBase> LoadAsync(CancellationToken cancellationToken = default);
}
