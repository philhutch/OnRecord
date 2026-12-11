using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat.Storage;
using OnRecord.Infrastructure.HumanCheck;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>Used human-check challenges in the SQLite file, until they expire, so a solution can't be replayed after a restart.</summary>
public sealed class SqliteSpentChallenges(SqliteChatStore store, TimeProvider? time = null) : ISpentChallenges, IStoreMaintenance
{
    private readonly SqliteChatStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<bool> TrySpendAsync(string challenge, DateTimeOffset expiresAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(challenge);
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO spent_challenges (challenge, expires_at) VALUES ($challenge, $expires) ON CONFLICT (challenge) DO NOTHING";
        insert.Parameters.AddWithValue("$challenge", challenge);
        insert.Parameters.AddWithValue("$expires", expiresAt.UtcTicks);
        return await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var delete = connection.CreateCommand();
        delete.CommandText = "DELETE FROM spent_challenges WHERE expires_at <= $now";
        delete.Parameters.AddWithValue("$now", (_time.GetUtcNow() - HumanCheckOptions.KeepSpentAfterExpiry).UtcTicks);
        return await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
