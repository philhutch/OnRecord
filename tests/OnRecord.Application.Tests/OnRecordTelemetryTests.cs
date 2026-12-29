using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Telemetry;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

public sealed class OnRecordTelemetryTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly ChatOptions _options = new();

    private AnswerVisitorQuestion Chat(IChatModel model, OnRecordMetrics? metrics = null)
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return new AnswerVisitorQuestion(
            model,
            new RecordToolbox(new RecordQueries(knowledge), knowledge, metrics),
            _guard,
            _log,
            knowledge,
            _options,
            metrics: metrics);
    }

    [Fact]
    public async Task Records_chat_ask_model_call_and_tool_call_spans_and_exact_metrics_without_pii()
    {
        const string sentinelQuestion = "SECRET-VISITOR-QUESTION-991";
        const string sentinelClientKey = "SECRET-CLIENT-KEY-772";
        const string sentinelAnswer = "SECRET-ANSWER-883";

        using var meterFactory = new TestMeterFactory();
        var metrics = new OnRecordMetrics(meterFactory);
        var activities = new ConcurrentBag<Activity>();
        var measurements = new List<RecordedMeasurement>();

        using var testRoot = new Activity("telemetry-test-root").Start();
        ChatAnswer answer;
        using (StartActivityListener(testRoot.TraceId, activities))
        using (StartMeterListener(meterFactory, measurements))
        {
            var model = new ScriptedModel(
                ScriptedModel.CheckAnd(sentinelQuestion, "find_evidence", new { skill = "Azure SQL" }),
                ScriptedModel.Say(sentinelAnswer) with { Usage = new ChatUsage(100, 20) { CacheReadTokens = 60, CacheWriteTokens = 15 } });

            answer = await Chat(model, metrics).AskAsync(new VisitorQuestion(sentinelQuestion, null, sentinelClientKey));
        }

        Assert.Equal(ChatOutcome.Answered, answer.Outcome);

        var ask = Assert.Single(activities, a => a.OperationName == "chat.ask");
        Assert.Equal("Answered", ask.GetTagItem("onrecord.chat.outcome"));
        Assert.Equal(2, ask.GetTagItem("onrecord.chat.rounds"));
        Assert.Equal(2, ask.GetTagItem("onrecord.chat.tool_calls"));
        Assert.True((long)ask.GetTagItem("onrecord.chat.tokens.reserved")! > 0);
        Assert.Equal(200L, ask.GetTagItem("onrecord.chat.tokens.input"));
        Assert.Equal(30L, ask.GetTagItem("onrecord.chat.tokens.output"));
        // Each model call carries its own cache reads and writes: none on the first, 60 and 15 on the second.
        var cacheTags = activities.Where(a => a.OperationName == "chat.model_call")
            .OrderBy(a => (int)a.GetTagItem("onrecord.chat.round")!)
            .Select(a => ((long)a.GetTagItem("onrecord.chat.tokens.cache_read")!, (long)a.GetTagItem("onrecord.chat.tokens.cache_write")!));
        Assert.Equal([(0L, 0L), (60L, 15L)], cacheTags);

        var modelCalls = activities.Where(a => a.OperationName == "chat.model_call").OrderBy(a => (int)a.GetTagItem("onrecord.chat.round")!).ToList();
        Assert.Equal(2, modelCalls.Count);
        Assert.Equal("ToolCalls", modelCalls[0].GetTagItem("onrecord.chat.stop_reason"));
        Assert.Equal("Finished", modelCalls[1].GetTagItem("onrecord.chat.stop_reason"));

        var toolCalls = activities.Where(a => a.OperationName == "chat.tool_call").ToList();
        Assert.Equal(2, toolCalls.Count);
        Assert.Equal(["check_question", "find_evidence"], toolCalls.Select(a => (string)a.GetTagItem("onrecord.tool.name")!).Order());
        Assert.All(toolCalls, t =>
        {
            Assert.Equal("chat", t.GetTagItem("onrecord.tool.host"));
            Assert.Equal(false, t.GetTagItem("onrecord.tool.is_error"));
        });

        // Exact assertions are safe under parallel test execution because IMeterFactory isolates this test's Meter.
        Assert.Equal(1, measurements.Where(m => m.Name == "onrecord.chat.questions").Sum(m => m.Value));
        Assert.Equal(1, measurements.Count(m => m.Name == "onrecord.chat.duration"));
        Assert.Equal(2, Assert.Single(measurements, m => m.Name == "onrecord.chat.rounds").Value);
        Assert.True(measurements.Where(m => m.Name == "onrecord.chat.tokens.reserved").Sum(m => m.Value) > 0);
        Assert.Equal(200, measurements.Where(m => m.Name == "onrecord.chat.tokens.input").Sum(m => m.Value));
        Assert.Equal(30, measurements.Where(m => m.Name == "onrecord.chat.tokens.output").Sum(m => m.Value));
        Assert.Equal(2, measurements.Where(m => m.Name == "onrecord.tool.calls").Sum(m => m.Value));
        Assert.Equal(2, measurements.Count(m => m.Name == "onrecord.tool.duration"));

        AssertNoPii(activities, measurements, sentinelQuestion, sentinelClientKey, sentinelAnswer, "Azure SQL");
    }

    [Fact]
    public void Sanitizes_unknown_tool_names_in_telemetry()
    {
        const string badToolName = "hallucinated_tool_SECRET_999";
        using var meterFactory = new TestMeterFactory();
        var metrics = new OnRecordMetrics(meterFactory);
        var activities = new ConcurrentBag<Activity>();
        var measurements = new List<RecordedMeasurement>();

        using var testRoot = new Activity("telemetry-test-root").Start();
        ToolResultContent result;
        using (StartActivityListener(testRoot.TraceId, activities))
        using (StartMeterListener(meterFactory, measurements))
        {
            var knowledge = RecordQueriesTests.Knowledge();
            var toolbox = new RecordToolbox(new RecordQueries(knowledge), knowledge, metrics);

            result = toolbox.Run(new ToolCallContent("c1", badToolName, JsonSerializer.SerializeToElement(new { })));
        }

        Assert.True(result.IsError);
        var span = Assert.Single(activities, a => a.OperationName == "chat.tool_call");
        Assert.Equal("unknown", span.GetTagItem("onrecord.tool.name"));
        Assert.Equal(true, span.GetTagItem("onrecord.tool.is_error"));
        Assert.Equal(ActivityStatusCode.Error, span.Status);

        var toolCallMetric = Assert.Single(measurements, m => m.Name == "onrecord.tool.calls");
        Assert.Equal(1, toolCallMetric.Value);
        Assert.Equal("unknown", toolCallMetric.Tags["onrecord.tool.name"]);
        Assert.Equal(true, toolCallMetric.Tags["onrecord.tool.is_error"]);
        AssertNoPii(activities, measurements, badToolName);
    }

    [Fact]
    public async Task Records_small_talk_rejected_and_unavailable_outcomes_without_leaking_error_messages()
    {
        const string secretErrorMessage = "SECRET-UPSTREAM-BODY-441";
        using var meterFactory = new TestMeterFactory();
        var metrics = new OnRecordMetrics(meterFactory);
        var activities = new ConcurrentBag<Activity>();
        var measurements = new List<RecordedMeasurement>();

        using var testRoot = new Activity("telemetry-test-root").Start();
        using (StartActivityListener(testRoot.TraceId, activities))
        using (StartMeterListener(meterFactory, measurements))
        {
            var chat = Chat(new ScriptedModel(), metrics);
            await chat.AskAsync(new VisitorQuestion("   ", null, "client-1"));
            await chat.AskAsync(new VisitorQuestion("Hi!", null, "client-1"));

            var failingModel = new FailingModel(new InvalidOperationException(secretErrorMessage));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Chat(failingModel, metrics).AskAsync(new VisitorQuestion("Has Jordan used C#?", null, "client-1")));
        }

        var asks = activities.Where(a => a.OperationName == "chat.ask").ToList();
        Assert.Equal(3, asks.Count);
        var rejected = Assert.Single(asks, a => Equals(a.GetTagItem("onrecord.chat.outcome"), "Rejected"));
        Assert.Equal(0, rejected.GetTagItem("onrecord.chat.rounds"));
        var smallTalk = Assert.Single(asks, a => Equals(a.GetTagItem("onrecord.chat.outcome"), "SmallTalk"));
        Assert.Equal(0, smallTalk.GetTagItem("onrecord.chat.rounds"));
        var unavailable = Assert.Single(asks, a => Equals(a.GetTagItem("onrecord.chat.outcome"), "Unavailable"));
        Assert.Equal(ActivityStatusCode.Error, unavailable.Status);

        var outcomes = measurements
            .Where(m => m.Name == "onrecord.chat.questions")
            .Select(m => (string)m.Tags["onrecord.chat.outcome"]!)
            .Order()
            .ToList();
        Assert.Equal(["Rejected", "SmallTalk", "Unavailable"], outcomes);

        AssertNoPii(activities, measurements, secretErrorMessage);
    }

    [Fact]
    public async Task Records_a_job_match_by_its_counts_and_never_its_text()
    {
        const string secretErrorMessage = "SECRET-STORE-ERROR-662";
        const string sentinelClientKey = "SECRET-CLIENT-KEY-773";
        using var meterFactory = new TestMeterFactory();
        var metrics = new OnRecordMetrics(meterFactory);
        var activities = new ConcurrentBag<Activity>();
        var measurements = new List<RecordedMeasurement>();

        MatchJobPosting Match(IConversationLog log) =>
            new(new RecordQueries(RecordQueriesTests.Knowledge()), _guard, log, _options, new JobMatchOptions(), metrics: metrics);

        using var testRoot = new Activity("telemetry-test-root").Start();
        using (StartActivityListener(testRoot.TraceId, activities))
        using (StartMeterListener(meterFactory, measurements))
        {
            await Match(_log).MatchAsync(new JobPosting("Requirements\n- C# at sea\n- Kafka\nBenefits\n- Free lunch", null, sentinelClientKey));
            await Match(_log).MatchAsync(new JobPosting(" ", null, sentinelClientKey));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Match(new FailingLog(new InvalidOperationException(secretErrorMessage)))
                .MatchAsync(new JobPosting("Kafka", null, sentinelClientKey)));
        }

        var spans = activities.Where(a => a.OperationName == "job.match").ToDictionary(a => (string)a.GetTagItem("onrecord.match.outcome")!);
        Assert.Equal(["Matched", "Rejected", "Unavailable"], spans.Keys.Order());
        Assert.Equal(2, spans["Matched"].GetTagItem("onrecord.match.requirements"));
        Assert.Equal(1, spans["Matched"].GetTagItem("onrecord.match.requirements_found"));
        Assert.Equal(1, spans["Matched"].GetTagItem("onrecord.match.lines_skipped"));
        Assert.Equal(ActivityStatusCode.Error, spans["Unavailable"].Status);

        Assert.Equal(
            ["Matched", "Rejected", "Unavailable"],
            measurements.Where(m => m.Name == "onrecord.match.postings").Select(m => (string)m.Tags["onrecord.match.outcome"]!).Order());
        Assert.Equal(3, measurements.Count(m => m.Name == "onrecord.match.duration"));
        AssertNoPii(activities, measurements, secretErrorMessage, sentinelClientKey, "C#", "at sea", "Kafka", "lunch");
    }

    [Fact]
    public void Domain_and_application_have_no_aspire_or_opentelemetry_dependencies()
    {
        var assemblies = new[]
        {
            typeof(KnowledgeBase).Assembly,
            typeof(AnswerVisitorQuestion).Assembly,
        };

        foreach (var assembly in assemblies)
        {
            var forbidden = assembly.GetReferencedAssemblies()
                .Select(a => a.Name ?? "")
                .Where(name =>
                    name.StartsWith("Aspire", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("OpenTelemetry", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Azure.", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase))
                .ToList();

            Assert.Empty(forbidden);
        }
    }

    private static ActivityListener StartActivityListener(ActivityTraceId traceId, ConcurrentBag<Activity> captured)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == OnRecordTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    captured.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static MeterListener StartMeterListener(TestMeterFactory factory, List<RecordedMeasurement> captured)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (factory.Owns(instrument.Meter))
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };

        void Capture(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                dict[tag.Key] = tag.Value;
            }

            captured.Add(new RecordedMeasurement(instrument.Name, value, dict));
        }

        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Capture(instrument, value, tags));
        listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Capture(instrument, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Capture(instrument, value, tags));
        listener.Start();
        return listener;
    }

    private static void AssertNoPii(
        IEnumerable<Activity> activities,
        IEnumerable<RecordedMeasurement> measurements,
        params string[] forbiddenValues)
    {
        foreach (var forbidden in forbiddenValues)
        {
            foreach (var activity in activities)
            {
                Assert.DoesNotContain(forbidden, activity.DisplayName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(forbidden, activity.StatusDescription ?? "", StringComparison.OrdinalIgnoreCase);
                foreach (var tag in activity.TagObjects)
                {
                    Assert.DoesNotContain(forbidden, tag.Key, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(forbidden, tag.Value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
                }
            }

            foreach (var measurement in measurements)
            {
                foreach (var (key, value) in measurement.Tags)
                {
                    Assert.DoesNotContain(forbidden, key, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(forbidden, value?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    private sealed record RecordedMeasurement(string Name, double Value, Dictionary<string, object?> Tags);

    private sealed class TestMeterFactory : IMeterFactory
    {
        private readonly List<Meter> _meters = [];

        public Meter Create(MeterOptions options)
        {
            var meter = new Meter(options);
            _meters.Add(meter);
            return meter;
        }

        public bool Owns(Meter meter) => _meters.Contains(meter);

        public void Dispose()
        {
            foreach (var meter in _meters)
            {
                meter.Dispose();
            }

            _meters.Clear();
        }
    }

    private sealed class FailingLog(Exception failure) : IConversationLog
    {
        public Task<Conversation?> GetAsync(ConversationId id, CancellationToken cancellationToken = default) => Task.FromResult<Conversation?>(null);

        public Task AppendAsync(ConversationId id, ConversationTurn turn, CancellationToken cancellationToken = default) => Task.FromException(failure);
    }

    private sealed class FailingModel(Exception failure) : IChatModel
    {
        public int MaxOutputTokens => 100;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            Task.FromException<ChatModelReply>(failure);
    }
}
