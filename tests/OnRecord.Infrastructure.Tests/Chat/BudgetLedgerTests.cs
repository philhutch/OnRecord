using OnRecord.Application.Chat;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Tests.Chat;

public class BudgetLedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Round_trips_through_json()
    {
        var ledger = new BudgetLedger();
        ledger.Roll(Now);
        Assert.NotNull(ledger.TryReserve("r0", 200, 1000, Now.AddMinutes(10)));
        Assert.NotNull(ledger.TryReserve("r1", 300, 1000, Now.AddMinutes(10)));
        Assert.True(ledger.Settle("r0", ledger.Day, new ChatUsage(100, 20)));

        var copy = BudgetLedger.Parse(ledger.ToJson());

        Assert.Equal(ledger.Day, copy.Day);
        Assert.Equal(120, copy.Settled);
        Assert.Equal(420, copy.Committed);
        Assert.Equal("r1", Assert.Single(copy.Open).Id);
    }

    [Fact]
    public void An_expired_reservation_is_charged_in_full_then_corrected_by_a_late_settlement()
    {
        var ledger = new BudgetLedger();
        ledger.Roll(Now);
        Assert.NotNull(ledger.TryReserve("r1", 500, 1000, Now.AddMinutes(10)));

        ledger.Roll(Now.AddMinutes(11));
        Assert.Empty(ledger.Open);
        Assert.Equal(500, ledger.Committed);

        var copy = BudgetLedger.Parse(ledger.ToJson()); // the correction survives a save
        Assert.True(copy.Settle("r1", copy.Day, new ChatUsage(250, 50)));
        Assert.Equal(300, copy.Committed);
        Assert.Empty(copy.Expired);

        // Applied again (a store re-applying a write that went through): the correction isn't made twice.
        var again = BudgetLedger.Parse(copy.ToJson());
        Assert.False(again.Settle("r1", again.Day, new ChatUsage(250, 50)));
        Assert.Equal(300, again.Committed);
    }

    [Fact]
    public void Reserving_the_same_id_again_holds_the_tokens_once()
    {
        var ledger = new BudgetLedger();
        ledger.Roll(Now);
        var first = ledger.TryReserve("r1", 100, 150, Now.AddMinutes(10));

        var copy = BudgetLedger.Parse(ledger.ToJson());
        var again = copy.TryReserve("r1", 100, 150, Now.AddMinutes(12));

        Assert.Equal(first, again); // the reservation already held, even though another 100 wouldn't fit
        Assert.Equal(100, copy.Committed);
        Assert.Single(copy.Open);
    }

    [Fact]
    public void Reserving_an_id_that_expired_today_holds_nothing_more()
    {
        var ledger = new BudgetLedger();
        ledger.Roll(Now);
        Assert.NotNull(ledger.TryReserve("r1", 100, 1000, Now.AddMinutes(10)));
        ledger.Roll(Now.AddMinutes(11));

        Assert.NotNull(ledger.TryReserve("r1", 100, 1000, Now.AddMinutes(21)));
        Assert.Equal(100, ledger.Committed);
        Assert.Empty(ledger.Open);
    }

    [Fact]
    public void Settling_the_same_reservation_again_counts_it_once()
    {
        var ledger = new BudgetLedger();
        ledger.Roll(Now);
        Assert.NotNull(ledger.TryReserve("r1", 100, 1000, Now.AddMinutes(10)));
        Assert.True(ledger.Settle("r1", ledger.Day, new ChatUsage(30, 10)));

        var copy = BudgetLedger.Parse(ledger.ToJson());
        Assert.False(copy.Settle("r1", copy.Day, new ChatUsage(30, 10)));

        Assert.Equal(40, copy.Settled);
        Assert.Equal(40, copy.Committed);
    }

    [Fact]
    public void Question_window_admits_up_to_the_limit_per_hour()
    {
        var window = QuestionWindow.Parse(null);
        Assert.True(window.TryAdmit("q1", Now, 2));
        Assert.True(window.TryAdmit("q2", Now.AddMinutes(10), 2));
        Assert.False(window.TryAdmit("q3", Now.AddMinutes(20), 2));

        var copy = QuestionWindow.Parse(window.ToJson());
        Assert.True(copy.TryAdmit("q4", Now.AddMinutes(60), 2)); // the first question has left the hour
        Assert.Equal(Now.AddMinutes(120), copy.EmptyAfter);
    }

    [Fact]
    public void Question_window_counts_the_same_question_once()
    {
        var window = QuestionWindow.Parse(null);
        Assert.True(window.TryAdmit("q1", Now, 2));

        var copy = QuestionWindow.Parse(window.ToJson());
        Assert.True(copy.TryAdmit("q1", Now.AddSeconds(1), 2)); // re-applied: still admitted, not counted again
        Assert.True(copy.TryAdmit("q2", Now.AddMinutes(1), 2));
        Assert.False(copy.TryAdmit("q3", Now.AddMinutes(2), 2));
    }
}
