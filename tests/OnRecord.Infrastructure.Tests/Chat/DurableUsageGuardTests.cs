using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Chat.Storage;

namespace OnRecord.Infrastructure.Tests.Chat;

/// <summary>The same rules as <see cref="InMemoryUsageGuardTests"/>, plus what only a durable, shared store must do.</summary>
public class DurableUsageGuardTests
{
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 3, 10, 22, 0, 0, TimeSpan.Zero));

    private static UsageRequest From(string client) => new(client, ConversationId.New());

    private static UsageRequest PostingFrom(string client) => From(client) with { Kind = UsageKind.Posting };

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Limits_questions_per_client_per_hour_across_restarts(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { QuestionsPerClientPerHour = 2 };
        var guard = place.Guard(limits, _time);

        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);

        var restarted = place.Guard(limits, _time);
        Assert.False((await restarted.CheckAsync(From("a"))).Allowed);
        Assert.True((await restarted.CheckAsync(From("b"))).Allowed);

        _time.Now = _time.Now.AddMinutes(61);
        Assert.True((await restarted.CheckAsync(From("a"))).Allowed);
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Counts_postings_apart_from_questions_across_restarts(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { QuestionsPerClientPerHour = 1, PostingsPerClientPerHour = 2 };
        var guard = place.Guard(limits, _time);

        Assert.True((await guard.CheckAsync(PostingFrom("a"))).Allowed);
        Assert.True((await guard.CheckAsync(PostingFrom("a"))).Allowed);

        var restarted = place.Guard(limits, _time);
        var third = await restarted.CheckAsync(PostingFrom("a"));
        Assert.Equal((false, "Too many postings this hour."), (third.Allowed, third.Reason));
        Assert.True((await restarted.CheckAsync(PostingFrom("b"))).Allowed);
        Assert.True((await restarted.CheckAsync(From("a"))).Allowed);
        var question = await restarted.CheckAsync(From("a"));
        Assert.Equal((false, "Too many questions this hour."), (question.Allowed, question.Reason));

        _time.Now = _time.Now.AddMinutes(61);
        Assert.True((await restarted.CheckAsync(PostingFrom("a"))).Allowed);
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Reservations_hold_the_budget_and_settle_to_real_usage_across_restarts(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { DailyTokenBudget = 1000 };
        var guard = place.Guard(limits, _time);

        var held = await guard.ReserveAsync(From("a"), 600);
        Assert.NotNull(held);
        Assert.Null(await guard.ReserveAsync(From("b"), 500));

        var restarted = place.Guard(limits, _time);
        Assert.Null(await restarted.ReserveAsync(From("b"), 500)); // the open reservation survived
        await restarted.SettleAsync(held, new ChatUsage(150, 50));
        Assert.NotNull(await restarted.ReserveAsync(From("b"), 800)); // 200 used, 800 free
        Assert.Null(await restarted.ReserveAsync(From("b"), 1));
        Assert.False((await restarted.CheckAsync(From("c"))).Allowed); // a spent budget also stops new questions
        Assert.True((await restarted.CheckAsync(PostingFrom("c"))).Allowed); // but no posting, which costs no tokens
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task A_call_in_flight_over_midnight_counts_against_its_own_day(string kind)
    {
        var guard = DurableStores.NewLocation(kind).Guard(new UsageLimits { DailyTokenBudget = 1000 }, _time);
        _time.Now = new DateTimeOffset(2026, 3, 10, 23, 57, 0, TimeSpan.Zero);
        var late = await guard.ReserveAsync(From("a"), 900);

        _time.Now = _time.Now.AddMinutes(5); // past midnight, within the reservation timeout
        Assert.Null(await guard.ReserveAsync(From("b"), 1000)); // its 900 still held
        var early = await guard.ReserveAsync(From("b"), 100);
        Assert.NotNull(early);

        await guard.SettleAsync(late!, new ChatUsage(850, 50)); // charged to yesterday, not today
        await guard.SettleAsync(early, new ChatUsage(80, 20));

        Assert.NotNull(await guard.ReserveAsync(From("c"), 900));
        Assert.Null(await guard.ReserveAsync(From("c"), 1));

        _time.Now = _time.Now.AddMinutes(-5); // a clock step back never reopens the previous day
        Assert.Null(await guard.ReserveAsync(From("c"), 1));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task A_reservation_nobody_settles_is_charged_in_full_when_it_expires(string kind)
    {
        var limits = new UsageLimits { DailyTokenBudget = 1000, ReservationTimeoutMinutes = 10 };
        var guard = DurableStores.NewLocation(kind).Guard(limits, _time);
        Assert.NotNull(await guard.ReserveAsync(From("a"), 600)); // the server stops before settling

        _time.Now = _time.Now.AddMinutes(11);
        Assert.Null(await guard.ReserveAsync(From("b"), 401)); // the provider may have billed it: still counted
        Assert.NotNull(await guard.ReserveAsync(From("b"), 400));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task A_slow_call_settled_after_its_reservation_expired_is_charged_once_at_real_usage(string kind)
    {
        var limits = new UsageLimits { DailyTokenBudget = 1000, ReservationTimeoutMinutes = 10 };
        var guard = DurableStores.NewLocation(kind).Guard(limits, _time);
        var slow = await guard.ReserveAsync(From("a"), 600);

        _time.Now = _time.Now.AddMinutes(11);
        Assert.Null(await guard.ReserveAsync(From("b"), 401)); // charged 600 while it runs on

        await guard.SettleAsync(slow!, new ChatUsage(200, 100)); // replaces the 600, isn't added to it
        Assert.NotNull(await guard.ReserveAsync(From("b"), 700));
        Assert.Null(await guard.ReserveAsync(From("b"), 1));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task A_reservation_that_expires_after_midnight_is_charged_to_its_own_day(string kind)
    {
        var limits = new UsageLimits { DailyTokenBudget = 1000, ReservationTimeoutMinutes = 10 };
        var guard = DurableStores.NewLocation(kind).Guard(limits, _time);
        _time.Now = new DateTimeOffset(2026, 3, 10, 23, 55, 0, TimeSpan.Zero);
        var late = await guard.ReserveAsync(From("a"), 900);

        _time.Now = _time.Now.AddMinutes(11); // 00:06, expired, never settled
        Assert.NotNull(await guard.ReserveAsync(From("b"), 1000)); // yesterday's call doesn't use today's budget

        await guard.SettleAsync(late!, new ChatUsage(800, 50)); // a very late settlement still isn't charged to today
        Assert.Null(await guard.ReserveAsync(From("c"), 1));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Concurrent_reservations_from_several_instances_never_overspend(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { DailyTokenBudget = 1000 };
        var instances = Enumerable.Range(0, 4).Select(_ => place.Guard(limits, _time)).ToList();

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => Task.Run(() => instances[i % instances.Count].ReserveAsync(From($"c{i}"), 100))));

        Assert.Equal(10, results.Count(r => r is not null));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Postings_leave_a_quarter_of_the_budget_for_the_chat(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { DailyTokenBudget = 1000 };
        var instances = Enumerable.Range(0, 2).Select(_ => place.Guard(limits, _time)).ToList();

        // Six calls at once, and only two fit in the 750 that a posting can use.
        var calls = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => instances[i % 2].ReserveAsync(PostingFrom("a"), 300))));

        Assert.Equal(2, calls.Count(c => c is not null));
        Assert.NotNull(await instances[0].ReserveAsync(From("b"), 400));
        Assert.Null(await instances[1].ReserveAsync(From("b"), 1));
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Cleanup_deletes_only_clients_idle_for_an_hour(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var limits = new UsageLimits { QuestionsPerClientPerHour = 1 };
        var guard = place.Guard(limits, _time);
        await guard.CheckAsync(From("idle"));
        _time.Now = _time.Now.AddMinutes(30);
        await guard.CheckAsync(From("active"));

        _time.Now = _time.Now.AddMinutes(31);
        Assert.Equal(1, await ((IStoreMaintenance)guard).PurgeExpiredAsync());
        Assert.False((await guard.CheckAsync(From("active"))).Allowed); // still limited
        Assert.True((await guard.CheckAsync(From("idle"))).Allowed);
    }

    [Fact]
    public async Task Table_storage_retries_when_cleanup_deletes_a_client_between_read_and_write()
    {
        // Runs only with Table Storage available (see DurableStores); passes trivially otherwise.
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DurableStores.TablesVariable)))
        {
            return;
        }

        var place = DurableStores.NewLocation("tables");
        var guard = (OnRecord.Infrastructure.AzureTables.TableUsageGuard)place.Guard(new UsageLimits { QuestionsPerClientPerHour = 5 }, _time);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);

        var raced = false;
        guard.BeforeWrite = async () =>
        {
            if (!raced)
            {
                raced = true;
                _time.Now = _time.Now.AddMinutes(61);
                Assert.Equal(1, await guard.PurgeExpiredAsync()); // cleanup deletes the row that was just read
                _time.Now = _time.Now.AddMinutes(-61);
            }
        };

        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.True(raced);
    }

    [Theory]
    [MemberData(nameof(DurableStores.Kinds), MemberType = typeof(DurableStores))]
    public async Task Settling_the_same_reservation_twice_counts_it_once(string kind)
    {
        var place = DurableStores.NewLocation(kind);
        var guard = place.Guard(new UsageLimits { DailyTokenBudget = 150 }, _time);
        var first = await guard.ReserveAsync(From("a"), 100);
        Assert.NotNull(first);

        await guard.SettleAsync(first, new ChatUsage(30, 10));
        await place.Guard(new UsageLimits { DailyTokenBudget = 150 }, _time).SettleAsync(first, new ChatUsage(30, 10));

        // 40 used, so 110 still fits; counted twice (80) it wouldn't.
        Assert.NotNull(await guard.ReserveAsync(From("b"), 110));
    }

    [Fact]
    public async Task Table_storage_counts_a_write_once_when_its_reply_is_lost_and_it_is_retried()
    {
        // Runs only with Table Storage available (see DurableStores); passes trivially otherwise.
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DurableStores.TablesVariable)))
        {
            return;
        }

        var place = DurableStores.NewLocation("tables");
        var guard = (OnRecord.Infrastructure.AzureTables.TableUsageGuard)place.Guard(
            new UsageLimits { QuestionsPerClientPerHour = 2, DailyTokenBudget = 250 }, _time);
        var loseNextReply = false;
        var lost = 0;
        guard.AfterWrite = () =>
        {
            if (loseNextReply)
            {
                // What the client sees when its retry of a write that already went through is refused.
                loseNextReply = false;
                lost++;
                throw new Azure.RequestFailedException(412, "The write went through but its reply was lost.");
            }

            return Task.CompletedTask;
        };

        // The question is re-applied after the lost reply but counts once, so a second one this hour is allowed.
        loseNextReply = true;
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.True((await guard.CheckAsync(From("a"))).Allowed);
        Assert.False((await guard.CheckAsync(From("a"))).Allowed);

        // Held once (100), so a second 100 still fits in 250.
        loseNextReply = true;
        var first = await guard.ReserveAsync(From("b"), 100);
        Assert.NotNull(first);
        Assert.NotNull(await guard.ReserveAsync(From("c"), 100));

        // Settled once at 40, so 40 + 100 open leaves room for 110; settled twice (80) it wouldn't.
        loseNextReply = true;
        await guard.SettleAsync(first, new ChatUsage(30, 10));
        Assert.NotNull(await guard.ReserveAsync(From("d"), 110));
        Assert.Equal(3, lost);
    }

    [Fact]
    public void Rejects_a_reservation_timeout_below_a_minute()
    {
        var place = DurableStores.NewLocation("sqlite");
        Assert.Throws<ArgumentOutOfRangeException>(() => place.Guard(new UsageLimits { ReservationTimeoutMinutes = 0 }, _time));
    }
}
