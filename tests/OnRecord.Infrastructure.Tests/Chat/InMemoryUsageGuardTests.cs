using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.Tests.Chat;

public class InMemoryUsageGuardTests
{
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 22, 0, 0, TimeSpan.Zero));

    private static UsageRequest From(string client) => new(client, ConversationId.New());

    private static UsageRequest PostingFrom(string client) => From(client) with { Kind = UsageKind.Posting };

    [Fact]
    public async Task Limits_questions_per_client_per_hour()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { QuestionsPerClientPerHour = 2 }, _time);

        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.False((await guard.CheckAsync(From("a"))).Allowed);
        Assert.True((await guard.CheckAsync(From("b"))).Allowed);

        _time.Now = _time.Now.AddMinutes(61);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
    }

    [Fact]
    public async Task Counts_postings_apart_from_questions()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { QuestionsPerClientPerHour = 1, PostingsPerClientPerHour = 2 }, _time);

        Assert.True((await guard.CheckAsync(PostingFrom("a"))).Allowed);
        Assert.True((await guard.CheckAsync(PostingFrom("a"))).Allowed);
        var third = await guard.CheckAsync(PostingFrom("a"));
        Assert.Equal((false, "Too many postings this hour."), (third.Allowed, third.Reason));
        Assert.True((await guard.CheckAsync(PostingFrom("b"))).Allowed);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        var question = await guard.CheckAsync(From("a"));
        Assert.Equal((false, "Too many questions this hour."), (question.Allowed, question.Reason));

        _time.Now = _time.Now.AddMinutes(61);
        Assert.True((await guard.CheckAsync(PostingFrom("a"))).Allowed);
    }

    [Fact]
    public async Task Refuses_a_reservation_the_budget_cannot_cover_until_the_next_utc_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        var held = await guard.ReserveAsync(From("a"), 600);
        Assert.NotNull(held);
        Assert.Null(await guard.ReserveAsync(From("b"), 500)); // open reservations count, so concurrent calls can't overspend
        var other = await guard.ReserveAsync(From("b"), 400);
        Assert.NotNull(other);
        await guard.SettleAsync(held, new ChatUsage(500, 100));
        await guard.SettleAsync(other!, new ChatUsage(300, 100));

        _time.Now = _time.Now.AddHours(3); // past midnight UTC, nothing in flight
        Assert.NotNull(await guard.ReserveAsync(From("b"), 1000));
    }

    [Fact]
    public async Task Settling_replaces_the_reservation_with_real_usage()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        var held = await guard.ReserveAsync(From("a"), 900);
        await guard.SettleAsync(held!, new ChatUsage(150, 50));

        Assert.NotNull(await guard.ReserveAsync(From("b"), 800)); // 200 used, 800 free
        Assert.Null(await guard.ReserveAsync(From("b"), 1));
    }

    [Fact]
    public async Task A_spent_budget_also_stops_new_questions_but_no_posting()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        var held = await guard.ReserveAsync(From("a"), 1000);
        await guard.SettleAsync(held!, new ChatUsage(900, 100));

        Assert.False((await guard.CheckAsync(From("b"))).Allowed);
        Assert.True((await guard.CheckAsync(PostingFrom("b"))).Allowed); // it costs no tokens
    }

    [Fact]
    public async Task A_call_in_flight_over_midnight_keeps_its_reservation_and_counts_against_its_own_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);
        var late = await guard.ReserveAsync(From("a"), 900); // 22:00 UTC

        _time.Now = _time.Now.AddHours(3); // past midnight, the late call still running
        Assert.Null(await guard.ReserveAsync(From("b"), 1000)); // its 900 still held
        var early = await guard.ReserveAsync(From("b"), 100);
        Assert.NotNull(early);

        await guard.SettleAsync(late!, new ChatUsage(850, 50)); // charged to yesterday, not today
        await guard.SettleAsync(early!, new ChatUsage(80, 20));

        Assert.NotNull(await guard.ReserveAsync(From("c"), 900)); // today: 100 used, 900 free
        Assert.Null(await guard.ReserveAsync(From("c"), 1));
    }

    [Fact]
    public async Task A_failed_call_settled_in_full_does_not_hold_the_next_days_budget()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);
        var failed = await guard.ReserveAsync(From("a"), 700);
        await guard.SettleAsync(failed!, new ChatUsage(700, 0)); // what the use case does when a call throws

        Assert.Null(await guard.ReserveAsync(From("b"), 301)); // charged in full today
        _time.Now = _time.Now.AddHours(3);
        Assert.NotNull(await guard.ReserveAsync(From("b"), 1000)); // nothing carried into tomorrow
    }

    [Fact]
    public async Task A_clock_step_back_never_reopens_the_previous_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);
        _time.Now = _time.Now.AddHours(3); // new day
        var today = await guard.ReserveAsync(From("a"), 600);
        await guard.SettleAsync(today!, new ChatUsage(600, 0));

        _time.Now = _time.Now.AddHours(-3); // a stale or stepped-back reading from yesterday
        Assert.True((await guard.CheckAsync(From("b"))).Allowed);
        Assert.Null(await guard.ReserveAsync(From("b"), 401)); // today's 600 still counted
    }

    [Theory]
    [InlineData(0, 20, 1000)]
    [InlineData(30, 0, 1000)]
    [InlineData(30, 20, -1)]
    public void Rejects_limits_out_of_range(int questionsPerHour, int postingsPerHour, long dailyBudget)
    {
        var limits = new UsageLimits
        {
            QuestionsPerClientPerHour = questionsPerHour,
            PostingsPerClientPerHour = postingsPerHour,
            DailyTokenBudget = dailyBudget,
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryUsageGuard(limits, _time));
    }

    [Fact]
    public async Task Postings_leave_a_quarter_of_the_budget_for_the_chat()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        // Six calls at once, and only two fit in the 750 that a posting can use.
        var calls = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => guard.ReserveAsync(PostingFrom("a"), 300))));

        Assert.Equal(2, calls.Count(c => c is not null));
        Assert.NotNull(await guard.ReserveAsync(From("b"), 400));
        Assert.Null(await guard.ReserveAsync(From("b"), 1));
    }

    [Theory]
    [InlineData(1000, 750)]
    [InlineData(3, 3)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    public void The_chats_quarter_never_turns_a_budget_into_no_cap(long budget, long forPostings)
    {
        var limits = new UsageLimits { DailyTokenBudget = budget };

        Assert.Equal((forPostings, budget), (limits.DailyTokenBudgetFor(UsageKind.Posting), limits.DailyTokenBudgetFor(UsageKind.Question)));
    }

    [Fact]
    public async Task A_zero_budget_means_no_daily_cap()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 0 }, _time);

        Assert.NotNull(await guard.ReserveAsync(From("a"), 10_000_000));
        Assert.NotNull(await guard.ReserveAsync(PostingFrom("a"), 10_000_000));
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
    }
}
