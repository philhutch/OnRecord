using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Evaluation;

namespace OnRecord.Infrastructure.Tests.Evaluation;

public class RunTokenBudgetTests
{
    private static readonly UsageRequest Request = new("eval", ConversationId.New());

    [Fact]
    public async Task Settled_usage_counts_for_the_whole_run()
    {
        var budget = new RunTokenBudget(1_000);

        var first = await budget.ReserveAsync(Request, 900);
        await budget.SettleAsync(first!, new ChatUsage(500, 100));
        var second = await budget.ReserveAsync(Request, 400);
        var tooMuch = await budget.ReserveAsync(Request, 1);

        Assert.Equal(600, budget.Spent);
        Assert.NotNull(second);
        Assert.Null(tooMuch); // 600 settled + 400 open fills the budget.
        Assert.True((await budget.CheckAsync(Request)).Allowed);
    }

    [Fact]
    public async Task Spending_never_resets()
    {
        // No clock at all: unlike the daily budget, nothing clears at midnight UTC.
        var budget = new RunTokenBudget(100);
        await budget.SettleAsync((await budget.ReserveAsync(Request, 100))!, new ChatUsage(80, 20));

        Assert.Null(await budget.ReserveAsync(Request, 1));
        Assert.Equal(100, budget.Spent);
    }
}
