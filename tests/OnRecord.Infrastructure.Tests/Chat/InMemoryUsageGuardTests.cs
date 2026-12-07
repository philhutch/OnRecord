using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat;

namespace OnRecord.Infrastructure.Tests.Chat;

public class InMemoryUsageGuardTests
{
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 22, 0, 0, TimeSpan.Zero));

    private static UsageRequest From(string client) => new(client, ConversationId.New());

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
    public async Task Refuses_a_reservation_the_budget_cannot_cover_until_the_next_utc_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        var held = await guard.ReserveAsync(From("a"), 600);
        Assert.NotNull(held);
        Assert.Null(await guard.ReserveAsync(From("b"), 500)); // open reservations count, so concurrent calls can't overspend
        Assert.NotNull(await guard.ReserveAsync(From("b"), 400));

        _time.Now = _time.Now.AddHours(3); // past midnight UTC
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
    public async Task A_spent_budget_also_stops_new_questions()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        var held = await guard.ReserveAsync(From("a"), 1000);
        await guard.SettleAsync(held!, new ChatUsage(900, 100));

        Assert.False((await guard.CheckAsync(From("b"))).Allowed);
    }

    [Fact]
    public async Task Usage_settled_after_midnight_counts_for_the_new_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);
        var held = await guard.ReserveAsync(From("a"), 900);

        _time.Now = _time.Now.AddHours(3);
        await guard.SettleAsync(held!, new ChatUsage(300, 0));

        Assert.Null(await guard.ReserveAsync(From("b"), 701));
        Assert.NotNull(await guard.ReserveAsync(From("b"), 700));
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(30, -1)]
    public void Rejects_limits_out_of_range(int questionsPerHour, long dailyBudget)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryUsageGuard(
            new UsageLimits { QuestionsPerClientPerHour = questionsPerHour, DailyTokenBudget = dailyBudget }, _time));
    }

    [Fact]
    public async Task A_zero_budget_means_no_daily_cap()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 0 }, _time);

        Assert.NotNull(await guard.ReserveAsync(From("a"), 10_000_000));
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
    }
}
