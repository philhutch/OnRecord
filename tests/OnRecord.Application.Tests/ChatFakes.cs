using System.Collections.Concurrent;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Application.Tests;

/// <summary>A model that plays back replies in order and remembers every request.</summary>
internal sealed class ScriptedModel(params ChatModelReply[] replies) : IChatModel
{
    private readonly Queue<ChatModelReply> _replies = new(replies);

    public List<ChatRequest> Requests { get; } = [];

    public int MaxOutputTokens => 100;

    /// <summary>When set, the call with this index (from 0) waits for it before replying.</summary>
    public (int Call, TaskCompletionSource Release)? Hold { get; set; }

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        // Copy the messages: the use case keeps adding to its list.
        Requests.Add(request with { Messages = [.. request.Messages] });
        if (Hold is { } hold && Requests.Count - 1 == hold.Call)
        {
            await hold.Release.Task;
        }

        return _replies.Dequeue();
    }

    /// <summary>One model reply that calls several tools at once.</summary>
    public static ChatModelReply Calls(params (string Id, string Tool, object Arguments)[] calls) =>
        new(calls.Select(c => (ChatContent)new ToolCallContent(c.Id, c.Tool, JsonSerializer.SerializeToElement(c.Arguments))).ToList(),
            ChatStopReason.ToolCalls, new ChatUsage(100, 10));

    /// <summary>check_question on its own, with the visitor's language (defaults to English).</summary>
    public static ChatModelReply Check(string question, string visitorLanguage = "en") =>
        Call("check", "check_question", new { question, visitorLanguage });

    /// <summary>check_question plus one lookup, the usual first round.</summary>
    public static ChatModelReply CheckAnd(string question, string tool, object arguments, string visitorLanguage = "en") =>
        Calls(("check", "check_question", new { question, visitorLanguage }), ("lookup", tool, arguments));

    public static ChatModelReply Say(string text) =>
        new([new TextContent(text)], ChatStopReason.Finished, new ChatUsage(100, 20));

    public static ChatModelReply Call(string id, string tool, object arguments) =>
        new([new ToolCallContent(id, tool, JsonSerializer.SerializeToElement(arguments))], ChatStopReason.ToolCalls, new ChatUsage(100, 10));
}

/// <summary>
/// A model for the related work. It answers a call from its request, so that calls at the same time each get their own answer, and at
/// once unless it is told to hang.
/// </summary>
internal sealed class LineModel(Func<ChatRequest, ChatModelReply>? answer = null) : IChatModel
{
    private readonly ConcurrentQueue<ChatRequest> _requests = new();

    public IReadOnlyList<ChatRequest> Requests => [.. _requests];

    public int MaxOutputTokens => 100;

    /// <summary>A call with this line in it hangs until it is stopped.</summary>
    public string? NeverAnswers { get; init; }

    /// <summary>Whether a call that hangs goes on when it is stopped.</summary>
    public bool IgnoresStop { get; init; }

    /// <summary>Done when a call that hung was stopped.</summary>
    public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        _requests.Enqueue(request);
        if (NeverAnswers is not null && LinesOf(request).Contains(NeverAnswers))
        {
            try
            {
                await Task.Delay(Timeout.Infinite, IgnoresStop ? CancellationToken.None : cancellationToken);
            }
            finally
            {
                Stopped.TrySetResult();
            }
        }

        return (answer ?? Nothing)(request);
    }

    /// <summary>The posting's lines in a call, without what is on the page for them already.</summary>
    public static IReadOnlyList<string> LinesOf(ChatRequest request) =>
        [.. ((TextContent)request.Messages[^1].Content[^1]).Text.Split('\n').Skip(1).Where(l => l.Length > 0)
            .Select(l => l[(l.IndexOf(". ", StringComparison.Ordinal) + 2)..l.LastIndexOf(" [on the page already", StringComparison.Ordinal)])];

    public IReadOnlyList<string> LinesOf(int call) => LinesOf(Requests[call]);

    public static string TextOf(ChatRequest request) =>
        string.Concat(request.Messages.SelectMany(m => m.Content).OfType<TextContent>().Select(c => c.Text).Prepend(request.Instructions));

    /// <summary>The answer of a model that calls the tool with these entries.</summary>
    public static ChatModelReply Lines(params object[] entries) => ScriptedModel.Calls(("1", "relate_lines", new { lines = entries }));

    /// <summary>An entry for every line, with nothing in it.</summary>
    public static ChatModelReply Nothing(ChatRequest request) =>
        Lines([.. Enumerable.Range(1, LinesOf(request).Count).Select(i => new { line = i })]);
}

/// <summary>A clock that stands still until it is moved.</summary>
internal sealed class ManualTime(DateTimeOffset? now = null) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = now ?? new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by)
    {
        List<ManualTimer> due;
        lock (_gate)
        {
            _now += by;
            due = [.. _timers.Where(t => t.Due <= _now)];
            _timers.RemoveAll(due.Contains);
        }

        due.ForEach(t => t.Fire());
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualTime time, Action fire) : ITimer
    {
        public DateTimeOffset Due { get; private set; }

        public void Fire() => fire();

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time._gate)
            {
                time._timers.Remove(this);
                if (dueTime >= TimeSpan.Zero)
                {
                    Due = time._now + dueTime;
                    time._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeGuard : IUsageGuard
{
    private readonly Lock _gate = new();

    public bool Allow { get; set; } = true;

    /// <summary>How many model calls the budget allows; null for no limit.</summary>
    public int? CallsAllowed { get; set; }

    public List<long> Reservations { get; } = [];

    public List<UsageRequest> ReservedFor { get; } = [];

    public ChatUsage Recorded { get; private set; } = ChatUsage.None;

    public int SettleCalls { get; private set; }

    /// <summary>What to wait for on each settlement, by its number from 1; null for nothing.</summary>
    public Func<int, Task>? WhenSettling { get; set; }

    /// <summary>What was counted against a limit, or refused.</summary>
    public List<UsageRequest> Checked { get; } = [];

    public Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        Checked.Add(request);
        return Task.FromResult(Allow ? UsageDecision.Allow : UsageDecision.Deny("No."));
    }

    public Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (CallsAllowed is { } allowed && Reservations.Count >= allowed)
            {
                return Task.FromResult<UsageReservation?>(null);
            }

            Reservations.Add(tokens);
            ReservedFor.Add(request);
        }

        return Task.FromResult<UsageReservation?>(new UsageReservation(request, tokens, new DateOnly(2026, 1, 1)));
    }

    public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default)
    {
        int number;
        lock (_gate)
        {
            Recorded += actual;
            number = ++SettleCalls;
        }

        return WhenSettling?.Invoke(number) ?? Task.CompletedTask;
    }

    /// <summary>Waits until this many calls are settled, for one that is settled after the result.</summary>
    public async Task Settled(int calls)
    {
        for (var wait = 0; SettleCalls < calls && wait < 500; wait++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(calls, SettleCalls);
    }
}

internal sealed class FakeLog : IConversationLog
{
    public Dictionary<ConversationId, Conversation> Conversations { get; } = [];

    public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Conversations.GetValueOrDefault(id));

    public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) =>
        AppendAsync(id, turn, null, cancellationToken);

    public Task AppendAsync(ConversationId id, ConversationTurn turn, SourceTag? source, CancellationToken cancellationToken = default)
    {
        Conversations[id] = Conversations.TryGetValue(id, out var c)
            ? c with { Turns = [.. c.Turns, turn] }
            : new Conversation(id, turn.At, [turn]) { Source = source };
        return Task.CompletedTask;
    }
}
