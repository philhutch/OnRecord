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
        Assert.True(ledger.TryReserve("r1", 300, 1000, Now.AddMinutes(10)));
        ledger.Settle("r0", ledger.Day, new ChatUsage(100, 20));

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
        ledger.TryReserve("r1", 500, 1000, Now.AddMinutes(10));

        ledger.Roll(Now.AddMinutes(11));
        Assert.Empty(ledger.Open);
        Assert.Equal(500, ledger.Committed);

        var copy = BudgetLedger.Parse(ledger.ToJson()); // the correction survives a save
        copy.Settle("r1", copy.Day, new ChatUsage(250, 50));
        Assert.Equal(300, copy.Committed);
        Assert.Empty(copy.Expired);

    }

    [Fact]
    public void Question_window_admits_up_to_the_limit_per_hour()
    {
        var window = QuestionWindow.Parse(null);
        Assert.True(window.TryAdmit(Now, 2));
        Assert.True(window.TryAdmit(Now.AddMinutes(10), 2));
        Assert.False(window.TryAdmit(Now.AddMinutes(20), 2));

        var copy = QuestionWindow.Parse(window.ToJson());
        Assert.True(copy.TryAdmit(Now.AddMinutes(60), 2)); // the first question has left the hour
        Assert.Equal(Now.AddMinutes(120), copy.EmptyAfter);
    }
}
