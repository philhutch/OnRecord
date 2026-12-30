using Azure;
using Azure.Data.Tables;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.AzureTables;

/// <summary>
/// Per-client hourly limits and the daily token budget in Azure Table Storage, shared by every instance of the host.
/// The budget is one entity holding a <see cref="BudgetLedger"/>; each change is written with the ETag it was read
/// with (<c>If-Match</c>), and a write that lost a race reads again and retries, so instances can't overspend it.
/// Each client's recent questions are one entity in the <c>client</c> partition, and its recent postings another, updated the
/// same way.
/// </summary>
public sealed class TableUsageGuard : IUsageGuard, IStoreMaintenance
{
    private const string BudgetPartition = "budget";
    private const string BudgetRow = "ledger";
    private const string ClientPartition = "client";

    private readonly AzureTablesStore _store;
    private readonly UsageLimits _limits;
    private readonly TimeProvider _time;

    public TableUsageGuard(AzureTablesStore store, UsageLimits limits, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        limits.Validate();
        _time = time ?? TimeProvider.System;
    }

    public async Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);

        if (request.Kind == UsageKind.Question && _limits.DailyTokenBudget > 0)
        {
            var (ledger, _) = await ReadAsync(BudgetPartition, BudgetRow, cancellationToken).ConfigureAwait(false);
            var budget = BudgetLedger.Parse(ledger);
            budget.Roll(_time.GetUtcNow());
            if (budget.IsSpent(_limits.DailyTokenBudget))
            {
                return UsageDecision.Deny("The daily budget is used up.");
            }
        }

        // One id for every attempt, so a retried write can't count the question twice.
        var question = Guid.NewGuid().ToString("N");
        var admitted = false;
        await UpdateAsync(
            ClientPartition,
            UsageLimits.CountedUnder(request),
            (json, entity) =>
            {
                var window = QuestionWindow.Parse(json);
                admitted = window.TryAdmit(question, _time.GetUtcNow(), _limits.PerClientPerHour(request.Kind));
                entity["EmptyAfter"] = window.EmptyAfter;
                return admitted ? window.ToJson() : null;
            },
            cancellationToken).ConfigureAwait(false);
        return admitted ? UsageDecision.Allow : UsageLimits.TooMany(request.Kind);
    }

    public async Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        // One id for every attempt: if a write succeeded but its reply was lost, the retry finds the reservation
        // already held instead of holding the tokens twice.
        var id = Guid.NewGuid().ToString("N");
        UsageReservation? reservation = null;
        await UpdateAsync(
            BudgetPartition,
            BudgetRow,
            (json, _) =>
            {
                reservation = null;
                var now = _time.GetUtcNow();
                var ledger = BudgetLedger.Parse(json);
                ledger.Roll(now);
                if (ledger.TryReserve(id, tokens, _limits.DailyTokenBudgetFor(request.Kind), now.AddMinutes(_limits.ReservationTimeoutMinutes)) is not { } held)
                {
                    return null;
                }

                reservation = new UsageReservation(request, held.Tokens, held.Day) { Id = id };
                return ledger.ToJson();
            },
            cancellationToken).ConfigureAwait(false);
        return reservation;
    }

    public async Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(actual);
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        await UpdateAsync(
            BudgetPartition,
            BudgetRow,
            (json, _) =>
            {
                var ledger = BudgetLedger.Parse(json);
                ledger.Roll(_time.GetUtcNow());
                // Nothing to write if it was settled already (a retry of a write that succeeded).
                return ledger.Settle(reservation.Id, reservation.Day, actual) ? ledger.ToJson() : null;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the entities of clients who haven't asked within the last hour.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await _store.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var filter = TableClient.CreateQueryFilter($"PartitionKey eq {ClientPartition} and EmptyAfter le {now}");
        var idle = new List<TableEntity>();
        await foreach (var entity in _store.Usage.QueryAsync<TableEntity>(filter, select: ["PartitionKey", "RowKey"], cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            idle.Add(entity);
        }

        // Each only if nobody asked since it was read (its ETag).
        return await AzureTablesStore.DeleteAllAsync(_store.Usage, idle, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Test hook: runs between the read and the write of each update, to stage a race.</summary>
    internal Func<Task>? BeforeWrite { get; set; }

    /// <summary>
    /// Test hook: runs after a write succeeded, inside the conflict handling, to stage a write whose reply was lost
    /// (the client's retry of a write that already went through comes back as 412).
    /// </summary>
    internal Func<Task>? AfterWrite { get; set; }

    private async Task<(string? Json, TableEntity? Entity)> ReadAsync(string partition, string row, CancellationToken cancellationToken)
    {
        var found = await _store.Usage.GetEntityIfExistsAsync<TableEntity>(partition, row, cancellationToken: cancellationToken).ConfigureAwait(false);
        return found.HasValue ? (found.Value!.GetString("State"), found.Value) : (null, null);
    }

    /// <summary>
    /// Reads one entity, lets <paramref name="change"/> compute its new state (null: leave it as it is) and writes it
    /// back only if nobody else wrote in between; otherwise starts over.
    /// </summary>
    private async Task UpdateAsync(string partition, string row, Func<string?, TableEntity, string?> change, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < AzureTablesStore.MaxAttempts; attempt++)
        {
            var (json, existing) = await ReadAsync(partition, row, cancellationToken).ConfigureAwait(false);
            var entity = existing ?? new TableEntity(partition, row);
            var updated = change(json, entity);
            if (updated is null)
            {
                return;
            }

            if (BeforeWrite is not null)
            {
                await BeforeWrite().ConfigureAwait(false);
            }

            entity["State"] = updated;
            try
            {
                if (existing is null)
                {
                    await _store.Usage.AddEntityAsync(entity, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await _store.Usage.UpdateEntityAsync(entity, existing.ETag, TableUpdateMode.Replace, cancellationToken).ConfigureAwait(false);
                }

                if (AfterWrite is not null)
                {
                    await AfterWrite().ConfigureAwait(false);
                }

                return;
            }
            catch (RequestFailedException ex) when (AzureTablesStore.IsLostRace(ex) || (existing is not null && ex.Status == 404))
            {
                // 409/412: someone else wrote first, or this write went through but its reply was lost and the
                // client's retry was refused; the change is re-applied to what is there now, which is why every change
                // is safe to apply twice. 404 on a replace: cleanup deleted the entity after it was read, so it is
                // added afresh next time round. (A missing table fails the read or add instead, and isn't retried.)
                await AzureTablesStore.BackOffAsync(attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException("The usage limits are too busy to update right now.");
    }
}
