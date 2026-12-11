using Azure;
using Azure.Data.Tables;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>
/// Used human-check challenges in the usage table (partition <c>spent</c>), until they expire. Adding the same
/// challenge twice fails on the service, so two instances can't both accept one solution.
/// </summary>
public sealed class TableSpentChallenges(AzureTablesStore store, TimeProvider? time = null) : ISpentChallenges, IStoreMaintenance
{
    private const string Partition = "spent";

    private readonly AzureTablesStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<bool> TrySpendAsync(string challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(challenge);
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _store.Usage.AddEntityAsync(new TableEntity(Partition, challenge) { ["ExpiresAt"] = expiresAt }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;
        }
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        var filter = TableClient.CreateQueryFilter($"PartitionKey eq {Partition} and ExpiresAt le {_time.GetUtcNow()}");
        var expired = new List<TableEntity>();
        await foreach (var row in _store.Usage.QueryAsync<TableEntity>(filter, select: ["PartitionKey", "RowKey"], cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            expired.Add(row);
        }

        foreach (var batch in expired.Chunk(100))
        {
            try
            {
                await _store.Usage.SubmitTransactionAsync(
                    batch.Select(r => new TableTransactionAction(TableTransactionActionType.Delete, r, ETag.All)),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (TableTransactionFailedException)
            {
                // Another purge got there first; the rest go on the next run.
            }
        }

        return expired.Count;
    }
}
