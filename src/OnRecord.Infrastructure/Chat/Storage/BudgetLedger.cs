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
/// never settles it. An expired reservation is charged in full to its day, since the provider may well have billed
/// the call; if the call does settle later, the charge is corrected to its real usage. So an abandoned call can never
/// make the budget undercount.
/// <para>
/// Every change is keyed by reservation id and safe to apply twice, because a store may apply it again: a Table
/// Storage write that succeeded but whose reply was lost comes back as a conflict, and the change is re-read and
/// re-applied. Reserving an id that is already held holds nothing more; settling an id that is no longer open or
/// expired (it was settled already) changes nothing.
/// </para>
/// </summary>
public sealed class BudgetLedger
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The UTC day <see cref="Settled"/> belongs to.</summary>
    public DateOnly Day { get; set; }

    /// <summary>Tokens settled on <see cref="Day"/>.</summary>
    public long Settled { get; set; }

    public List<OpenReservation> Open { get; set; } = [];

    /// <summary>
    /// Reservations that expired on <see cref="Day"/> and were charged in full, kept until the day ends so a late
    /// settlement can replace the charge with real usage instead of adding to it.
    /// </summary>
    public List<OpenReservation> Expired { get; set; } = [];

    /// <summary>Settled usage plus every open reservation.</summary>
    [JsonIgnore]
    public long Committed => Settled + Open.Sum(r => r.Tokens);

    public static BudgetLedger Parse(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new BudgetLedger() : JsonSerializer.Deserialize<BudgetLedger>(json, Json) ?? new BudgetLedger();

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>
    /// Moves to <paramref name="now"/>'s UTC day (never back), then charges reservations that have expired in full to
    /// their own day: today's go into <see cref="Settled"/>, earlier days' were covered by that day's budget.
    /// </summary>
    public void Roll(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today > Day)
        {
            Day = today;
            Settled = 0;
            Expired.Clear();
        }

        foreach (var expired in Open.Where(r => r.ExpiresAt <= now).ToList())
        {
            Open.Remove(expired);
            if (expired.Day == Day)
            {
                Settled += expired.Tokens;
                Expired.Add(expired);
            }
        }
    }

    /// <summary>True when a positive <paramref name="budget"/> has nothing left. Call <see cref="Roll"/> first.</summary>
    public bool IsSpent(long budget) => budget > 0 && Committed >= budget;

    /// <summary>
    /// Holds <paramref name="tokens"/> under <paramref name="id"/> until <paramref name="expiresAt"/> and returns the
    /// reservation, or returns null when the budget can't cover them. If <paramref name="id"/> is already held (or
    /// expired today and was charged), returns that reservation and holds nothing more.
    /// </summary>
    public OpenReservation? TryReserve(string id, long tokens, long budget, DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        ArgumentOutOfRangeException.ThrowIfNegative(tokens);
        if ((Open.Find(r => r.Id == id) ?? Expired.Find(r => r.Id == id)) is { } held)
        {
            return held;
        }

        if (budget > 0 && Committed + tokens > budget)
        {
            return null;
        }

        var reservation = new OpenReservation(id, Day, tokens, expiresAt);
        Open.Add(reservation);
        return reservation;
    }

    /// <summary>
    /// Replaces a reservation with real usage and returns true, or returns false when there was nothing to settle
    /// (it was settled already). A reservation from an earlier day was covered by that day's budget, so its usage isn't
    /// charged to today. One that expired today was already charged in full, so the charge is corrected to the real
    /// usage rather than added to.
    /// </summary>
    public bool Settle(string id, DateOnly reservedOn, ChatUsage actual)
    {
        ArgumentNullException.ThrowIfNull(actual);
        var open = Open.Find(r => r.Id == id);
        var expired = Expired.Find(r => r.Id == id);
        if (open is null && expired is null)
        {
            return false;
        }

        if (open is not null)
        {
            Open.Remove(open);
        }

        if (expired is not null)
        {
            Expired.Remove(expired);
            Settled = Math.Max(0, Settled - expired.Tokens);
        }

        if (reservedOn == Day)
        {
            Settled += actual.Total;
        }

        return true;
    }
}

public sealed record OpenReservation(string Id, DateOnly Day, long Tokens, DateTimeOffset ExpiresAt);
