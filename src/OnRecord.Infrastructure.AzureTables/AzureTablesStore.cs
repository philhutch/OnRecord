using Azure;
using Azure.Data.Tables;
using Azure.Identity;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>Settings for the Azure Table Storage store (<c>Chat:Store:AzureTables</c>).</summary>
public sealed class AzureTablesOptions
{
    /// <summary>A storage connection string, such as <c>UseDevelopmentStorage=true</c> for Azurite. Keep it in a secret store.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The table service endpoint, such as <c>https://account.table.core.windows.net</c>, used with the host's
    /// managed identity (or any other <c>DefaultAzureCredential</c> source) when no connection string is set.
    /// </summary>
    public string? ServiceUri { get; set; }

    /// <summary>Start of the two table names (<c>{prefix}Usage</c> and <c>{prefix}Conversations</c>). Letters and digits only.</summary>
    public string TablePrefix { get; set; } = "OnRecord";
}

/// <summary>The two tables, created on first use.</summary>
public sealed class AzureTablesStore
{
    /// <summary>How many times a write that lost a race is tried again before giving up.</summary>
    internal const int MaxAttempts = 20;

    private readonly SemaphoreSlim _creating = new(1, 1);
    private volatile bool _created;

    public AzureTablesStore(AzureTablesOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.TablePrefix) || !char.IsAsciiLetter(options.TablePrefix[0])
            || !options.TablePrefix.All(char.IsAsciiLetterOrDigit) || options.TablePrefix.Length > 40)
        {
            throw new ArgumentException("Chat:Store:AzureTables:TablePrefix must start with a letter and hold only letters and digits (at most 40).", nameof(options));
        }

        TableServiceClient service;
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            service = new TableServiceClient(options.ConnectionString);
        }
        else if (Uri.TryCreate(options.ServiceUri, UriKind.Absolute, out var endpoint))
        {
            service = new TableServiceClient(endpoint, new DefaultAzureCredential());
        }
        else
        {
            throw new ArgumentException("Set Chat:Store:AzureTables:ConnectionString, or Chat:Store:AzureTables:ServiceUri to use a managed identity.", nameof(options));
        }

        Endpoint = service.Uri;
        Usage = service.GetTableClient(options.TablePrefix + "Usage");
        Conversations = service.GetTableClient(options.TablePrefix + "Conversations");
    }

    /// <summary>The table service that the settings point at. On this computer only for the storage emulator (Azurite).</summary>
    public Uri Endpoint { get; }

    internal TableClient Usage { get; }

    internal TableClient Conversations { get; }

    /// <summary>Creates the tables if they don't exist yet. A failure is tried again on the next call.</summary>
    public async Task EnsureCreatedAsync(CancellationToken cancellationToken = default)
    {
        if (_created)
        {
            return;
        }

        await _creating.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_created)
            {
                await Usage.CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
                await Conversations.CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
                _created = true;
            }
        }
        finally
        {
            _creating.Release();
        }
    }

    internal static bool IsLostRace(RequestFailedException ex) => ex.Status is 409 or 412;

    /// <summary>
    /// Deletes rows and returns how many this call deleted. One at a time, because the service reports a row that
    /// another cleanup already deleted (404) without failing, which lets each deletion be counted exactly. Any other
    /// failure is thrown, so the caller sees it. A row is deleted only if unchanged since it was read (its ETag).
    /// </summary>
    internal static async Task<int> DeleteAllAsync(TableClient table, IEnumerable<TableEntity> rows, CancellationToken cancellationToken)
    {
        var deleted = 0;
        foreach (var row in rows)
        {
            try
            {
                using var response = await table.DeleteEntityAsync(row.PartitionKey, row.RowKey, row.ETag, cancellationToken).ConfigureAwait(false);
                if (response.Status != 404)
                {
                    deleted++;
                }
            }
            catch (RequestFailedException ex) when (ex.Status is 404 or 412)
            {
                // Gone already, or changed since it was read (for example a client who asked again): left for now.
            }
        }

        return deleted;
    }

    /// <summary>A short random wait before trying a write again, so racing writers spread out.</summary>
    internal static Task BackOffAsync(int attempt, CancellationToken cancellationToken) =>
        Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 20) * Math.Min(attempt + 1, 10)), cancellationToken);
}
