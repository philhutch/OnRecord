using Microsoft.Data.Sqlite;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Chat.Sqlite;

/// <summary>
/// Per-client hourly limits and the daily token budget in a SQLite file, so they survive restarts. Each check,
/// reservation and settlement is one write transaction, so concurrent requests (also from other processes on the same
/// machine) can't overspend the budget.
/// </summary>
public sealed class SqliteUsageGuard : IUsageGuard, IStoreMaintenance
{
    private readonly SqliteChatStore _store;
    private readonly UsageLimits _limits;
    private readonly TimeProvider _time;

    public SqliteUsageGuard(SqliteChatStore store, UsageLimits limits, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        limits.Validate();
        _time = time ?? TimeProvider.System;
    }

    public async Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction();
        var now = _time.GetUtcNow();

        if (request.Kind == UsageKind.Question && _limits.DailyTokenBudget > 0)
        {
            var ledger = await ReadLedgerAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            ledger.Roll(now);
            if (ledger.IsSpent(_limits.DailyTokenBudget))
            {
                return UsageDecision.Deny("The daily budget is used up.");
            }
        }

        var key = UsageLimits.CountedUnder(request);
        await using var read = Command(connection, transaction, "SELECT asked FROM usage_clients WHERE client_key = $key");
        read.Parameters.AddWithValue("$key", key);
        var window = QuestionWindow.Parse(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string);
        if (!window.TryAdmit(Guid.NewGuid().ToString("N"), now, _limits.PerClientPerHour(request.Kind)))
        {
            return UsageLimits.TooMany(request.Kind);
        }

        await using var write = Command(connection, transaction, """
            INSERT INTO usage_clients (client_key, asked, empty_after) VALUES ($key, $asked, $emptyAfter)
            ON CONFLICT (client_key) DO UPDATE SET asked = excluded.asked, empty_after = excluded.empty_after
            """);
        write.Parameters.AddWithValue("$key", key);
        write.Parameters.AddWithValue("$asked", window.ToJson());
        write.Parameters.AddWithValue("$emptyAfter", window.EmptyAfter.UtcTicks);
        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return UsageDecision.Allow;
    }

    public async Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        var id = Guid.NewGuid().ToString("N");
        UsageReservation? reservation = null;
        await UpdateLedgerAsync(
            (ledger, now) =>
            {
                if (ledger.TryReserve(id, tokens, _limits.DailyTokenBudgetFor(request.Kind), now.AddMinutes(_limits.ReservationTimeoutMinutes)) is { } held)
                {
                    reservation = new UsageReservation(request, held.Tokens, held.Day) { Id = id };
                    return true;
                }

                return false;
            },
            cancellationToken).ConfigureAwait(false);
        return reservation;
    }

    public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(actual);
        return UpdateLedgerAsync(
            (ledger, _) => ledger.Settle(reservation.Id, reservation.Day, actual),
            cancellationToken);
    }

    /// <summary>Deletes the rows of clients who haven't asked within the last hour.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var delete = Command(connection, null, "DELETE FROM usage_clients WHERE empty_after <= $now");
        delete.Parameters.AddWithValue("$now", _time.GetUtcNow().UtcTicks);
        return await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Loads the ledger, applies <paramref name="change"/> and saves it, all in one write transaction.</summary>
    private async Task UpdateLedgerAsync(Func<BudgetLedger, DateTimeOffset, bool> change, CancellationToken cancellationToken)
    {
        await using var connection = await _store.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction();
        var ledger = await ReadLedgerAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        ledger.Roll(now);
        if (!change(ledger, now))
        {
            return;
        }

        await using var write = Command(connection, transaction, """
            INSERT INTO usage_budget (id, ledger) VALUES (1, $ledger)
            ON CONFLICT (id) DO UPDATE SET ledger = excluded.ledger
            """);
        write.Parameters.AddWithValue("$ledger", ledger.ToJson());
        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BudgetLedger> ReadLedgerAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        await using var read = Command(connection, transaction, "SELECT ledger FROM usage_budget WHERE id = 1");
        return BudgetLedger.Parse(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string);
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }
}
