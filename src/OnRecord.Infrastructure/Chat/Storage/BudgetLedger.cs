using System.Text.Json;
using System.Text.Json.Serialization;
using OnRecord.Application.Chat;

namespace OnRecord.Infrastructure.Chat.Storage;

/// <summary>
/// The site-wide daily token budget as one small document: today's settled usage and every open reservation. Shared
/// stores load it, change it and save it back in one atomic step (a transaction, or a write that fails when someone
/// else wrote first), so every adapter applies the same rules as <see cref="InMemoryUsageGuard"/>:
/// open reservations count whichever day they were made on, a call counts against the day it reserved on, and the
/// day only moves forward. Unlike the in-memory guard, a reservation expires, because a server that stops mid-call
/// never settles it.
/// </summary>
public sealed class BudgetLedger
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The UTC day <see cref="Settled"/> belongs to.</summary>
    public DateOnly Day { get; set; }

    /// <summary>Tokens settled on <see cref="Day"/>.</summary>
    public long Settled { get; set; }

    public List<OpenReservation> Open { get; set; } = [];

    /// <summary>Settled usage plus every open reservation.</summary>
    [JsonIgnore]
    public long Committed => Settled + Open.Sum(r => r.Tokens);

    public static BudgetLedger Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new BudgetLedger() : JsonSerializer.Deserialize<BudgetLedger>(json, Json) ?? new BudgetLedger();

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Moves to <paramref name="now"/>'s UTC day (never back) and drops reservations that have expired.</summary>
    public void Roll(DateTimeOffset now)
    {
        Open.RemoveAll(r => r.ExpiresAt <= now);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today > Day)
        {
            Day = today;
            Settled = 0;
        }
    }

    /// <summary>True when a positive <paramref name="budget"/> has nothing left. Call <see cref="Roll"/> first.</summary>
    public bool IsSpent(long budget) => budget > 0 && Committed >= budget;

    /// <summary>Holds <paramref name="tokens"/> until <paramref name="expiresAt"/>, or returns false when the budget can't cover them.</summary>
    public bool TryReserve(string id, long tokens, long budget, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        if (budget > 0 && Committed + tokens > budget)
        {
            return false;
        }

        Open.Add(new OpenReservation(id, Day, tokens, expiresAt));
        return true;
    }

    /// <summary>
    /// Replaces a reservation with real usage. A reservation from an earlier day was covered by that day's budget, so its
    /// usage isn't charged to today. One that already expired is still charged if it is from today.
    /// </summary>
    public void Settle(string id, DateOnly reservedOn, ChatUsage actual)
    {
        ArgumentNullException.ThrowIfNull(actual);
        Open.RemoveAll(r => r.Id == id);
        if (reservedOn == Day)
        {
            Settled += actual.Total;
        }
    }
}

public sealed record OpenReservation(string Id, DateOnly Day, long Tokens, DateTimeOffset ExpiresAt);
