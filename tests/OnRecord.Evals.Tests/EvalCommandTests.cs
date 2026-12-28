using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;

namespace OnRecord.Evals.Tests;

public sealed class EvalCommandTests : IDisposable
{
    private static readonly string Knowledge = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
    private static readonly string Suite = Path.Combine(AppContext.BaseDirectory, "examples", "evals", "jordan-sample.yaml");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "onrecord-eval-tests-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly List<LiveModelSettings> _models = [];

    private Task<int> Run(params string[] args) => Run(new SayingModel("Not used."), args);

    private Task<int> Run(IChatModel model, params string[] args) =>
        EvalCommand.RunAsync(args, _output, _error, settings =>
        {
            _models.Add(settings);
            return model;
        });

    [Fact]
    public async Task Tier_1_passes_for_the_example_without_a_model()
    {
        var code = await Run("--knowledge", Knowledge, "--suite", Suite);

        Assert.Equal(EvalCommand.Success, code);
        Assert.Matches(@"Tier 1 \(deterministic\): (\d+) of \1 passed", _output.ToString());
        Assert.DoesNotContain("Tier 2", _output.ToString());
        Assert.Empty(_models);
    }

    [Fact]
    public async Task Live_stops_when_the_search_model_is_missing()
    {
        var code = await Run("--knowledge", Knowledge, "--suite", Suite, "--live", "--model", "claude-test", "--search-model", _scratch);

        Assert.Equal(EvalCommand.UsageError, code);
        Assert.Contains("get-search-model.sh", _error.ToString());
    }

    [Fact]
    public async Task Live_stops_when_the_search_model_is_damaged()
    {
        Directory.CreateDirectory(_scratch);
        await File.WriteAllTextAsync(Path.Combine(_scratch, "vocab.txt"), "[PAD]\n[UNK]\n[CLS]\n[SEP]\n[MASK]\ntenant\n");
        await File.WriteAllTextAsync(Path.Combine(_scratch, "model.onnx"), "not a model");

        var code = await Run("--knowledge", Knowledge, "--suite", Suite, "--live", "--model", "claude-test", "--search-model", _scratch);

        Assert.Equal(EvalCommand.UsageError, code);
        Assert.Contains("model.onnx", _error.ToString());
    }

    [Fact]
    public async Task Live_runs_the_live_cases_and_writes_json()
    {
        var json = Path.Combine(_scratch, "report.json");
        var instructions = Path.Combine(_scratch, "style.txt");
        Directory.CreateDirectory(_scratch);
        await File.WriteAllTextAsync(instructions, "Keep answers short.");
        var model = new SayingModel("Jordan Sample is a senior backend developer at Contoso.");

        var code = await Run(model,
            "--knowledge", Knowledge, "--suite", Suite, "--only", "broad question",
            "--live", "--model", "claude-test", "--effort", "low", "--instructions", instructions, "--json", json);

        // The model never calls a tool, so the evidence gate gives the not-on-record reply and the case fails.
        Assert.Equal(EvalCommand.CasesFailed, code);
        Assert.Equal([new LiveModelSettings("claude-test", "low", 2048)], _models);
        Assert.Contains("Keep answers short.", model.Instructions);
        var text = _output.ToString();
        Assert.Contains("Tier 2 (live model), 1 cases with claude-test", text);
        Assert.Contains("FAIL  [normal] A broad question is answered from the record  (0 tool calls", text);
        Assert.Contains("Answer was the not-on-record reply", text);
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        Assert.True(report.RootElement.GetProperty("tier1")[0].GetProperty("passed").GetBoolean());
        var live = report.RootElement.GetProperty("tier2")[0];
        Assert.False(live.GetProperty("passed").GetBoolean());
        Assert.Equal(1, live.GetProperty("usage").GetProperty("modelCalls").GetInt32());
    }

    [Theory]
    [InlineData("--knowledge")]
    [InlineData("--live")]
    [InlineData("--model", "claude-test")]
    [InlineData("--token-budget", "1000")]
    [InlineData("--token-budget", "lots")]
    [InlineData("--only", "no such case")]
    [InlineData("--bogus")]
    public async Task Bad_options_are_usage_errors(params string[] extra)
    {
        string[] args = extra[0] == "--knowledge" ? ["--knowledge", Knowledge] : ["--knowledge", Knowledge, "--suite", Suite, .. extra];

        var code = await Run(args);

        Assert.Equal(EvalCommand.UsageError, code);
        Assert.Contains("Run with --help", _error.ToString());
    }

    [Fact]
    public async Task A_missing_suite_is_invalid_input()
    {
        var code = await Run("--knowledge", Knowledge, "--suite", Path.Combine(_scratch, "missing.yaml"));

        Assert.Equal(EvalCommand.InvalidInput, code);
        Assert.Contains("does not exist", _error.ToString());
    }

    [Fact]
    public async Task Help_lists_the_options()
    {
        Assert.Equal(EvalCommand.Success, await Run("--help"));
        Assert.Contains("--token-budget", _output.ToString());
    }

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    /// <summary>A model that always gives the same answer without calling a tool.</summary>
    private sealed class SayingModel(string text) : IChatModel
    {
        public string Instructions { get; private set; } = "";

        public int MaxOutputTokens => 100;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Instructions = request.Instructions;
            return Task.FromResult(new ChatModelReply([new TextContent(text)], ChatStopReason.Finished, new ChatUsage(10, 5)));
        }
    }
}
