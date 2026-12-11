namespace OnRecord.Infrastructure.Chat.Storage;

/// <summary>
/// Deletes data that has passed its retention: expired conversations, and limit rows for clients who haven't asked
/// in the last hour. Stores that can't expire rows by themselves implement it; the host runs it on a timer, and it can
/// also run on its own as a scheduled job (<c>OnRecord.ChatApi --cleanup</c>).
/// </summary>
public interface IStoreMaintenance
{
    /// <summary>Deletes what has expired and returns how many records went.</summary>
    Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default);
}
