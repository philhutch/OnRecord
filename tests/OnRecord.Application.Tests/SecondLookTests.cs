using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>The optional model call that reads a draft beside the lookup results (#183).</summary>
public class SecondLookTests
{
    private const string Question = "Which project moved to Azure SQL?";
    private const string NotOnRecord = "Not on record.";
    private const string Report = "credit || At Fabrikam, Jordan moved the platform || Under contoso.";

    private readonly ChatOptions _options = new() { SecondLook = true };
    private readonly FakeGuard _guard = new();

    private static KnowledgeBase Knowledge() => RecordQueriesTests.Knowledge();

    private static Project Migration => Knowledge().Projects.Single(p => p.Id == "migration");

    /// <summary>An answer that the word check has nothing against.</summary>
    private static string Right => $"Jordan worked on {Migration.Title}.";

    private AnswerVisitorQuestion Chat(IChatModel model, TimeProvider? time = null)
    {
        var knowledge = Knowledge();
        return new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), _guard, new FakeLog(), knowledge, _options, time);
    }

    private async Task<(ChatAnswer Answer, ScriptedModel Model)> Ask(params ChatModelReply[] replies)
    {
        var model = new ScriptedModel(replies);
        return (await Chat(model).AskAsync(new VisitorQuestion(Question, null, "client-1")), model);
    }

    private static ChatModelReply Open(string language = "en") =>
        ScriptedModel.CheckAnd(Question, "get_project", new { idOrTitle = "migration" }, language);

    private static string LastText(ChatRequest request) => Assert.IsType<TextContent>(Assert.Single(request.Messages[^1].Content)).Text;

    [Fact]
    public async Task It_is_off_unless_the_owner_turns_it_on()
    {
        Assert.False(new ChatOptions().SecondLook);
        _options.SecondLook = false;

        var (answer, model) = await Ask(Open(), ScriptedModel.Say(Right));

        Assert.Equal(Right, answer.Answer);
        Assert.Null(answer.SecondLook);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task It_reads_the_draft_beside_what_the_lookups_returned()
    {
        var (answer, model) = await Ask(Open(), ScriptedModel.Say(Right + "\n>> What else?"), ScriptedModel.Say("OK"));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal(["What else?"], answer.Suggestions);
        Assert.Equal("passed", answer.SecondLook);
        Assert.Equal(3, model.Requests.Count);
        Assert.Equal(3, _guard.SettleCalls);

        var look = model.Requests[^1];
        Assert.Empty(look.Tools);
        Assert.False(look.Cache);
        Assert.Single(look.Messages);
        var text = LastText(look);
        Assert.Contains("get_project: {", text);
        Assert.Contains(Migration.Story, text);
        Assert.Contains($"<question>\n{Question}\n</question>", text);
        Assert.Contains($"<draft>\n{Right}\n</draft>", text);
    }

    [Fact]
    public async Task A_wrong_draft_goes_back_once_and_the_corrected_answer_is_shown()
    {
        const string corrected = "Jordan did that at Contoso.";
        var (answer, model) = await Ask(
            Open(), ScriptedModel.Say(Right), ScriptedModel.Say(Report), ScriptedModel.Say(corrected), ScriptedModel.Say("OK"));

        Assert.Equal(corrected, answer.Answer);
        Assert.Equal("corrected", answer.SecondLook);
        Assert.Contains("At Fabrikam, Jordan moved the platform", LastText(model.Requests[3]));
        Assert.Contains(corrected, LastText(model.Requests[4]));
    }

    [Fact]
    public async Task The_model_can_look_up_more_before_it_corrects_the_draft()
    {
        var (answer, model) = await Ask(
            Open(),
            ScriptedModel.Say(Right),
            ScriptedModel.Say(Report),
            ScriptedModel.Call("more", "list_experience", new { }),
            ScriptedModel.Say(Right),
            ScriptedModel.Say("OK"));

        Assert.Equal(Right, answer.Answer);
        Assert.Contains("list_experience: [", LastText(model.Requests[^1]));
    }

    [Fact]
    public async Task A_draft_that_is_still_wrong_gets_the_fallback()
    {
        var (answer, model) = await Ask(
            Open(), ScriptedModel.Say(Right), ScriptedModel.Say(Report), ScriptedModel.Say(Right), ScriptedModel.Say("fact || 2024 || 2023"));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Empty(answer.Sources);
        Assert.Equal("rejected", answer.SecondLook);
        Assert.Equal(5, model.Requests.Count);
    }

    [Fact]
    public async Task A_wrong_draft_gets_the_fallback_when_no_round_is_left()
    {
        _options.MaxToolRounds = 2;

        var (answer, model) = await Ask(Open(), ScriptedModel.Say(Right), ScriptedModel.Say(Report));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal(3, model.Requests.Count);
    }

    [Fact]
    public async Task It_never_lets_through_what_the_other_checks_turn_down()
    {
        var (answer, model) = await Ask(
            ScriptedModel.Check(Question), ScriptedModel.Say(Right));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Null(answer.SecondLook);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task The_not_on_record_reply_gets_none()
    {
        var (answer, model) = await Ask(Open(), ScriptedModel.Say(NotOnRecord));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Null(answer.SecondLook);
        Assert.Equal(2, model.Requests.Count);
    }

    [Theory]
    [InlineData("I'm not sure what you mean.", ChatStopReason.Finished)]
    [InlineData("", ChatStopReason.Finished)]
    [InlineData("credit || cut off", ChatStopReason.TooLong)]
    [InlineData("", ChatStopReason.Refused)]
    public async Task A_reply_that_says_nothing_clear_leaves_the_answer_as_it_is(string text, ChatStopReason stop)
    {
        var (answer, _) = await Ask(
            Open(), ScriptedModel.Say(Right), new ChatModelReply([new TextContent(text)], stop, new ChatUsage(1, 1)));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("unavailable", answer.SecondLook);
    }

    [Fact]
    public async Task A_spent_budget_leaves_the_answer_as_it_is()
    {
        _guard.CallsAllowed = 2;

        var (answer, _) = await Ask(Open(), ScriptedModel.Say(Right));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("unavailable", answer.SecondLook);
    }

    [Fact]
    public async Task A_corrected_draft_that_nobody_could_check_gets_the_fallback()
    {
        _guard.CallsAllowed = 4;

        var (answer, _) = await Ask(Open(), ScriptedModel.Say(Right), ScriptedModel.Say(Report), ScriptedModel.Say(Right));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal("rejected", answer.SecondLook);
    }

    [Fact]
    public async Task A_call_that_fails_leaves_the_answer_as_it_is()
    {
        var answer = await Chat(new LookModel(_ => throw new HttpRequestException("down"))).AskAsync(new VisitorQuestion(Question, null, "client-1"));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("unavailable", answer.SecondLook);
    }

    [Fact]
    public async Task A_call_that_takes_too_long_leaves_the_answer_as_it_is()
    {
        var time = new ManualTime();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new LookModel(async stop =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, stop);
            return ScriptedModel.Say("OK");
        });

        var asked = Chat(model, time).AskAsync(new VisitorQuestion(Question, null, "client-1"));
        await started.Task;
        time.Advance(SecondLook.TimeLimit);
        var answer = await asked.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("unavailable", answer.SecondLook);
        await _guard.Settled(3); // a call that was stopped is still paid for
    }

    [Fact]
    public async Task It_stops_waiting_when_a_stopped_call_cannot_be_settled()
    {
        var time = new ManualTime();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _guard.WhenSettling = n => n == 3 ? new TaskCompletionSource().Task : Task.CompletedTask;
        var model = new LookModel(async stop =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, stop);
            return ScriptedModel.Say("OK");
        });

        var asked = Chat(model, time).AskAsync(new VisitorQuestion(Question, null, "client-1"));
        await started.Task;
        time.Advance(SecondLook.TimeLimit);
        var answer = await asked.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("unavailable", answer.SecondLook);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_fails_after_the_wait_ended_is_still_observed(bool stopped)
    {
        var unobserved = new ConcurrentQueue<Exception>();
        void Note(object? sender, UnobservedTaskExceptionEventArgs e) => unobserved.Enqueue(e.Exception);
        TaskScheduler.UnobservedTaskException += Note;
        try
        {
            await LateFailure(stopped);
            for (var i = 0; i < 3; i++)
            {
                await Task.Delay(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Note;
        }

        Assert.DoesNotContain(unobserved, e => e.ToString().Contains("late store failure", StringComparison.Ordinal));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task LateFailure(bool stopped)
    {
        var time = new ManualTime();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _guard.WhenSettling = n =>
        {
            if (n != 3)
            {
                return Task.CompletedTask;
            }

            waiting.TrySetResult();
            return settling.Task;
        };
        var model = new LookModel(async stop =>
        {
            if (stopped)
            {
                waiting.TrySetResult();
                await Task.Delay(Timeout.Infinite, stop);
            }

            return ScriptedModel.Say("OK");
        });

        var asked = Chat(model, time).AskAsync(new VisitorQuestion(Question, null, "client-1"));
        await waiting.Task;
        time.Advance(SecondLook.TimeLimit);
        Assert.Equal(Right, (await asked.WaitAsync(TimeSpan.FromSeconds(10))).Answer);
        await _guard.Settled(3);
        settling.SetException(new IOException("late store failure"));
        _guard.WhenSettling = null;
    }

    [Theory]
    [InlineData("OK", "passed")]
    [InlineData(Report, "corrected")]
    public async Task Its_finding_counts_when_the_budget_store_fails(string found, string look)
    {
        _guard.WhenSettling = n => n == 3 ? Task.FromException(new IOException("store down")) : Task.CompletedTask;

        var (answer, _) = await Ask(Open(), ScriptedModel.Say(Right), ScriptedModel.Say(found), ScriptedModel.Say(Right), ScriptedModel.Say("OK"));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal(look, answer.SecondLook);
    }

    [Fact]
    public async Task It_stops_waiting_for_a_budget_store_that_hangs()
    {
        var time = new ManualTime();
        var settling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _guard.WhenSettling = n =>
        {
            if (n != 3)
            {
                return Task.CompletedTask;
            }

            settling.SetResult();
            return new TaskCompletionSource().Task;
        };

        var asked = Chat(new ScriptedModel(Open(), ScriptedModel.Say(Right), ScriptedModel.Say("OK")), time).AskAsync(new VisitorQuestion(Question, null, "client-1"));
        await settling.Task;
        time.Advance(SecondLook.TimeLimit);
        var answer = await asked.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(Right, answer.Answer);
        Assert.Equal("passed", answer.SecondLook);
    }

    [Fact]
    public async Task A_visitor_who_leaves_stops_it()
    {
        using var left = new CancellationTokenSource();
        var model = new LookModel(async stop =>
        {
            await left.CancelAsync();
            stop.ThrowIfCancellationRequested();
            return ScriptedModel.Say("OK");
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Chat(model).AskAsync(new VisitorQuestion(Question, null, "client-1"), left.Token));
    }

    [Fact]
    public async Task It_comes_before_the_translation()
    {
        var (answer, model) = await Ask(
            Open("fr"), ScriptedModel.Say(Right), ScriptedModel.Say(Report), ScriptedModel.Say(Right), ScriptedModel.Say(Report),
            ScriptedModel.Say("not a translation"));

        // The fallback is translated, or given as it is when that fails. The wrong draft never gets to the translator.
        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal("rejected", answer.SecondLook);
        Assert.DoesNotContain(Migration.Title, string.Concat(model.Requests[5].Messages.SelectMany(m => m.Content).OfType<TextContent>().Select(c => c.Text)));
    }

    [Fact]
    public async Task The_trace_says_what_it_did_and_not_what_it_read()
    {
        Activity? ask = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == OnRecordTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a => ask = a.OperationName == "chat.ask" && a.GetTagItem("onrecord.chat.second_look") is not null ? a : ask,
        };
        ActivitySource.AddActivityListener(listener);

        await Ask(Open(), ScriptedModel.Say(Right), ScriptedModel.Say(Report), ScriptedModel.Say(Right), ScriptedModel.Say(Report));

        Assert.NotNull(ask);
        Assert.Equal("rejected", ask.GetTagItem("onrecord.chat.second_look"));
        Assert.Equal("second_look", ask.GetTagItem("onrecord.chat.fallback"));
        Assert.DoesNotContain(ask.TagObjects, t => t.Value is string text && text.Contains("Fabrikam", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("OK", 0)]
    [InlineData("OK.", 0)]
    [InlineData("- credit || a || b\nfact || c || d", 2)]
    [InlineData("Credit || a || b", 1)]
    [InlineData("Here is what I found:\nfact || c || d", 1)]
    public void Reads_the_reply(string text, int wrong)
    {
        var result = SecondLook.Read(ScriptedModel.Say(text));

        Assert.True(result.Done);
        Assert.Equal(wrong, result.Wrong.Count);
    }

    /// <summary>Opens the project, gives the right answer, and leaves the second look to <paramref name="look"/>.</summary>
    private sealed class LookModel(Func<CancellationToken, Task<ChatModelReply>> look) : IChatModel
    {
        private int _calls;

        public int MaxOutputTokens => 100;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) => ++_calls switch
        {
            1 => Task.FromResult(Open()),
            2 => Task.FromResult(ScriptedModel.Say(Right)),
            _ => look(cancellationToken),
        };
    }
}
