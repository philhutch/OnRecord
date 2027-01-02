using Azure;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>
/// Reads the conversation log that <see cref="TableConversationLog"/> writes. It never creates the tables, so an identity
/// with the Storage Table Data Reader role on the conversations table is enough.
/// </summary>
public sealed class TableConversationReader(AzureTablesStore store) : IConversationReader
{
    private readonly AzureTablesStore _store = store ?? throw new ArgumentNullException(nameof(store));

    public async Task<IReadOnlyList<Conversation>> ListAsync(DateTimeOffset startedSince, CancellationToken cancellationToken = default)
    {
        // Every turn holds the start of its conversation, so this never returns half of one.
        var filter = TableClient.CreateQueryFilter($"StartedAt ge {startedSince}");
        var conversations = new Dictionary<string, List<TableEntity>>(StringComparer.Ordinal);
        try
        {
            // Follows the service's pages of at most 1,000 rows.
            await foreach (var row in _store.Conversations.QueryAsync<TableEntity>(filter, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                if (!conversations.TryGetValue(row.PartitionKey, out var rows))
                {
                    conversations.Add(row.PartitionKey, rows = []);
                }

                rows.Add(row);
            }
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == TableErrorCode.TableNotFound)
        {
            return []; // No chat has been logged yet.
        }

        var list = new List<Conversation>(conversations.Count);
        foreach (var (key, rows) in conversations)
        {
            if (ConversationId.TryParse(key, out var id))
            {
                TableConversationRows.Sort(rows);
                list.Add(TableConversationRows.Conversation(id.Value, rows));
            }
        }

        return [.. list.OrderByDescending(c => c.StartedAt).ThenBy(c => c.Id.Value, StringComparer.Ordinal)];
    }
}
