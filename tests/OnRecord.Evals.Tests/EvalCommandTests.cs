using System.Collections.Concurrent;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Text;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.Evals.Tests;

public sealed class EvalCommandTests : IDisposable
{
    private static readonly string Knowledge = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
    private static readonly string Suite = Path.Combine(AppContext.BaseDirectory, "examples", "evals", "jordan-sample.yaml");
    private static readonly string LargeKnowledge = Path.Combine(AppContext.BaseDirectory, "examples", "evals", "jordan-large");
    private static readonly string LargeSuite = LargeKnowledge + ".yaml";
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
    public async Task Tier_1_passes_for_the_large_chat_suite_without_a_model()
    {
        var largeChatSuite = Path.Combine(AppContext.BaseDirectory, "examples", "evals", "jordan-large-chat.yaml");

        var code = await Run("--knowledge", LargeKnowledge, "--suite", largeChatSuite);

        Assert.Equal(EvalCommand.Success, code);
        Assert.Matches(@"Tier 1 \(deterministic\): (\d+) of \1 passed", _output.ToString());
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
        Assert.Equal([new LiveModelSettings("claude-test", "low", 4096)], _models);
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
    [InlineData(true)]
    [InlineData(false)]
    public async Task Live_reports_what_the_second_look_did(bool on)
    {
        var json = Path.Combine(_scratch, "report.json");
        Directory.CreateDirectory(_scratch);
        string[] args = ["--knowledge", Knowledge, "--suite", Suite, "--only", "broad question", "--live", "--model", "claude-test", "--json", json];

        // The look's reply is neither OK nor a report, so it counts as no look at all.
        await Run(new AnsweringModel("Jordan Sample is a senior backend developer at Contoso.", look: "Maybe."), on ? [.. args, "--second-look"] : args);

        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        var live = report.RootElement.GetProperty("tier2")[0];
        Assert.Equal(on, _output.ToString().Contains("second look: unavailable", StringComparison.Ordinal));
        Assert.Equal(on ? "unavailable" : null, live.TryGetProperty("secondLook", out var look) ? look.GetString() : null);
        Assert.Equal(on ? 3 : 2, live.GetProperty("usage").GetProperty("modelCalls").GetInt32());
    }

    [Fact]
    public async Task Live_matches_the_postings_and_holds_them_to_the_limits()
    {
        var json = Path.Combine(_scratch, "report.json");
        var model = new PointingModel();

        var code = await Run(model, "--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test", "--json", json);

        // It points to nothing, so the lines with nothing on record are the only ones that pass.
        Assert.Equal(EvalCommand.CasesFailed, code);
        var text = _output.ToString();
        Assert.DoesNotContain("Tier 1", text);
        Assert.Contains("Tier 2 (live model), 14 job postings with claude-test", text);
        Assert.Contains("  Cloud engineer for a hosting company, run 2, backwards  (1 model calls", text);
        Assert.Contains("FAIL  In other words on record: the right skill: 0 of 90 (at least 81)", text);
        Assert.Contains("PASS  Nothing on record, but something was picked: 0 of 111 (at most 22)", text);
        Assert.Contains("PASS  Matched on record, but moved to closest: 0 of 57 (at most 1)", text);
        Assert.Contains("FAIL  Asks for years: every job that fits, up to three: 0 of ", text);
        Assert.Contains("Job postings that are held back: 5 of 9 limits kept", text);
        Assert.Equal(54, model.Requests.Count);
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        Assert.Equal(42, report.RootElement.GetProperty("postings").GetArrayLength());
        var line = report.RootElement.GetProperty("postings")[0].GetProperty("lines")[0];
        Assert.Equal(("otherWords", "missed"), (line.GetProperty("kind").GetString(), line.GetProperty("failure").GetString()));
        Assert.False(report.RootElement.GetProperty("limits")[0].GetProperty("kept").GetBoolean());
    }

    [Fact]
    public async Task Tuning_and_only_choose_the_postings()
    {
        await Run(new PointingModel(), "--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test", "--tuning", "--only", "engineer");

        var text = _output.ToString();
        Assert.Contains("Cloud engineer for a hosting company, run 1", text);
        Assert.DoesNotContain("run 2", text);
        Assert.DoesNotContain("Reliability engineer", text);
        Assert.DoesNotContain("held back", text);
    }

    [Fact]
    public async Task Tuning_counts_only_the_postings_that_it_runs()
    {
        string[] args = ["--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test", "--tuning"];
        var model = new PointingModel();

        var heldBack = await Run(model, [.. args, "--only", "Reliability engineer"]);

        Assert.Equal(EvalCommand.UsageError, heldBack);
        Assert.Empty(model.Requests);
        Assert.Contains("Every posting is held back, and --tuning leaves those out", _error.ToString());

        await Run(model, args);
        Assert.Contains("Tier 2 (live model), 9 job postings with claude-test", _output.ToString());
    }

    [Fact]
    public async Task A_posting_has_limits_of_its_own()
    {
        var usual = new PointingModel();
        var other = new PointingModel();
        string[] args = ["--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test", "--tuning", "--only", "Cloud engineer", "--max-output-tokens", "2000"];

        await Run(usual, args);
        await Run(other, [.. args, "--posting-output-tokens", "9000"]);
        var tooLong = await Run(other, [.. args, "--posting-time-limit", "601"]);

        Assert.All(usual.Requests, r => Assert.Equal(8000, r.MaxOutputTokens));
        Assert.All(other.Requests, r => Assert.Equal(9000, r.MaxOutputTokens));
        Assert.NotEmpty(other.Requests);
        Assert.Equal(EvalCommand.UsageError, tooLong);
        Assert.Contains("--posting-time-limit needs a whole number from 1 to 600, not '601'.", _error.ToString());
    }

    [Fact]
    public async Task A_posting_that_takes_longer_than_its_limit_is_not_complete()
    {
        await Run(new PointingModel { Takes = TimeSpan.FromSeconds(30) }, "--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test",
            "--tuning", "--only", "Cloud engineer", "--posting-time-limit", "1");

        Assert.Contains("FAIL  Postings with every line looked at in time: 0 of 1 (at least 1)", _output.ToString());
    }

    /// <summary>
    /// What a visitor may ask for is open-ended, so a case with a product proves something only when nothing in here knows that product:
    /// not the prompt, not the code, and not the example records.
    /// </summary>
    [Fact]
    public async Task No_product_in_the_cases_is_in_the_prompt_the_code_or_the_example_skills()
    {
        var small = await new FileKnowledgeStore(Knowledge).LoadAsync();
        var large = await new FileKnowledgeStore(LargeKnowledge).LoadAsync();
        var postings = (await EvalSuiteFile.LoadAsync(Suite, small)).Postings.Concat((await EvalSuiteFile.LoadAsync(LargeSuite, large)).Postings);
        var products = postings.SelectMany(p => p.Lines).SelectMany(l => l.Products).Distinct().ToList();
        var model = new PointingModel();
        await Run(model, "--knowledge", LargeKnowledge, "--suite", LargeSuite, "--live", "--model", "claude-test", "--tuning", "--only", "fashion");
        var request = model.Requests.First();
        var prompt = request.Instructions + JsonSerializer.Serialize(request.Tools);
        var skills = small.Skills.Concat(large.Skills).SelectMany(s => s.Names.Append(s.Note ?? "")).ToList();
        var code = Directory.EnumerateFiles(Path.Combine(Root(), "src", "OnRecord.Application"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(File.ReadLines)
            .Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .ToList();

        Assert.True(products.Count >= 40);
        Assert.Contains("You connect the lines of a job posting", prompt);
        Assert.Contains(code, l => l.Contains("You connect the lines of a job posting", StringComparison.Ordinal));
        Assert.DoesNotContain(products, p => TermMatcher.ContainsTerm(prompt, p));
        Assert.DoesNotContain(products, p => skills.Exists(s => TermMatcher.ContainsTerm(s, p)));
        Assert.Empty(products.SelectMany(p => code.Where(l => TermMatcher.ContainsTerm(l, p)).Select(l => $"{p}: {l.Trim()}")));
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "OnRecord.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The tests have to run inside the repository.");
        }

        return folder.FullName;
    }

    [Theory]
    [InlineData("--tuning")]
    [InlineData("--second-look")]
    [InlineData("--knowledge")]
    [InlineData("--live")]
    [InlineData("--model", "claude-test")]
    [InlineData("--token-budget", "1000")]
    [InlineData("--token-budget", "lots")]
    [InlineData("--posting-output-tokens", "9000")]
    [InlineData("--posting-time-limit", "30")]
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

    /// <summary>A model that looks up the profile, answers, and then says what its second look found.</summary>
    private sealed class AnsweringModel(string answer, string look) : IChatModel
    {
        private int _calls;

        public int MaxOutputTokens => 100;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(_calls++ switch
            {
                0 => new ChatModelReply(
                    [
                        new ToolCallContent("check", "check_question", JsonSerializer.SerializeToElement(new { question = "Tell me about Jordan.", visitorLanguage = "en" })),
                        new ToolCallContent("lookup", "get_profile", JsonSerializer.SerializeToElement(new { })),
                    ],
                    ChatStopReason.ToolCalls, new ChatUsage(10, 5)),
                1 => new ChatModelReply([new TextContent(answer)], ChatStopReason.Finished, new ChatUsage(10, 5)),
                _ => new ChatModelReply([new TextContent(look)], ChatStopReason.Finished, new ChatUsage(10, 5)),
            });
    }

    /// <summary>A model that looks at every line of a posting and points to nothing.</summary>
    private sealed class PointingModel : IChatModel
    {
        public ConcurrentQueue<ChatRequest> Requests { get; } = new();

        public int MaxOutputTokens => 100;

        public TimeSpan Takes { get; init; }

        public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Enqueue(request);
            await Task.Delay(Takes, cancellationToken);
            var lines = ((TextContent)request.Messages[^1].Content[^1]).Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1;
            var answer = JsonSerializer.SerializeToElement(new { lines = Enumerable.Range(1, lines).Select(i => new { line = i }) });
            return new ChatModelReply([new ToolCallContent("1", "relate_lines", answer)], ChatStopReason.ToolCalls, new ChatUsage(10, 5));
        }
    }
}
