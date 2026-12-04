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
    public async Task Stops_everyone_once_the_daily_budget_is_spent_until_the_next_utc_day()
    {
        var guard = new InMemoryUsageGuard(new UsageLimits { DailyTokenBudget = 1000 }, _time);

        await guard.RecordAsync(From("a"), new ChatUsage(900, 100));
        Assert.False((await guard.CheckAsync(From("b"))).Allowed);

        _time.Now = _time.Now.AddHours(3); // past midnight UTC
        Assert.True((await guard.CheckAsync(From("b"))).Allowed);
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

        await guard.RecordAsync(From("a"), new ChatUsage(10_000_000, 0));

        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
    }
}
