using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Anthropic;
using OnRecord.Application.Evaluation;
using OnRecord.Application.JobMatch;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.LocalSearch;
using ChatOptions = OnRecord.Application.Chat.ChatOptions;

namespace OnRecord.Evals;

/// <summary>Model settings for the live tier, from the command line.</summary>
internal sealed record LiveModelSettings(string Model, string? Effort, int MaxOutputTokens);

/// <summary>The command line for the eval harness.</summary>
internal static class EvalCommand
{
    public const int Success = 0;
    public const int CasesFailed = 1;
    public const int UsageError = 2;
    public const int InvalidInput = 3;

    /// <summary>The live tier stops spending once its questions have used this many tokens, unless told otherwise.</summary>
    public const long DefaultTokenBudget = 1_000_000;

    public const string Usage = """
        Checks a knowledge folder against a suite of normal, tricky and hostile questions.

        Usage:
          onrecord-eval --knowledge <folder> --suite <file> [--live --model <id>] [options]

        Tier 1 always runs: every case against the deterministic lookups. No model, no cost.
        Tier 2 runs with --live: each question case that has a "live" block goes through the chat
        use case with a real model, and each job posting is matched with it, three times over. It
        spends credits and reads the key from ANTHROPIC_API_KEY.

        Options:
          --knowledge <folder>       The knowledge folder to test.
          --suite <file>             The eval suite (YAML). See docs/evaluation.md.
          --only <text>              Run only the cases and postings whose name contains this text.
          --json <file>              Also write the results as JSON.
          --live                     Run tier 2 as well.
          --model <id>               Tier 2: the Claude model id, such as claude-opus-5-5. Required with --live.
          --effort <level>           Tier 2: optional effort (low, medium, high, xhigh, max).
          --max-output-tokens <n>    Tier 2: most tokens in one model reply to a question. Default: 4096, as the chat API.
          --posting-output-tokens <n>
                                     Tier 2: most tokens in one model reply about a job posting. Default: 8000, as
                                     the chat API.
          --posting-time-limit <s>   Tier 2: seconds for one job posting. Default: 20, as the chat API.
          --search-model <folder>    Tier 2: also use the chat's local search, with the model in this folder.
                                     See docs/search.md.
          --tuning                   Tier 2: run each posting once, without the ones that are held back. For work
                                     on the prompt.
          --instructions <file>      Tier 2: your Chat:ExtraInstructions, so the eval uses your site's wording rules.
          --token-budget <n>         Tier 2: stop spending after this many tokens in all. Default: 1000000.
          --help                     Show this help.

        Exit codes: 0 every case passed, 1 a case or a limit for the postings failed, 2 a usage error, 3 the folder or suite is invalid.
        """;

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<LiveModelSettings, IChatModel> modelFactory,
        CancellationToken cancellationToken = default)
    {
        string? knowledgePath = null, suitePath = null, only = null, jsonPath = null, model = null, effort = null, instructionsPath = null, searchModelPath = null;
        string? seedsPath = null;
        var seedMode = "after";
        var (quotes, secondLook, repeat) = (false, false, 1);
        var (live, tuning) = (false, false);
        var maxOutputTokens = new AnthropicChatModelOptions().MaxOutputTokens;
        var matchOptions = new JobMatchOptions();
        var tokenBudget = DefaultTokenBudget;
        var liveLimitsGiven = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    await output.WriteLineAsync(Usage);
                    return Success;
                case "--knowledge" when i + 1 < args.Length:
                    knowledgePath = args[++i];
                    break;
                case "--suite" when i + 1 < args.Length:
                    suitePath = args[++i];
                    break;
                case "--only" when i + 1 < args.Length:
                    only = args[++i];
                    break;
                case "--json" when i + 1 < args.Length:
                    jsonPath = args[++i];
                    break;
                case "--live":
                    live = true;
                    break;
                case "--second-look":
                    secondLook = true;
                    break;
                case "--quotes":
                    quotes = true;
                    break;
                case "--seeds" when i + 1 < args.Length:
                    seedsPath = args[++i];
                    break;
                case "--seed-mode" when i + 1 < args.Length:
                    seedMode = args[++i];
                    break;
                case "--repeat" when i + 1 < args.Length:
                    repeat = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--tuning":
                    tuning = true;
                    break;
                case "--model" when i + 1 < args.Length:
                    model = args[++i];
                    break;
                case "--effort" when i + 1 < args.Length:
                    effort = args[++i];
                    break;
                case "--search-model" when i + 1 < args.Length:
                    searchModelPath = args[++i];
                    break;
                case "--instructions" when i + 1 < args.Length:
                    instructionsPath = args[++i];
                    break;
                case "--max-output-tokens" or "--posting-output-tokens" or "--posting-time-limit" or "--token-budget" when i + 1 < args.Length:
                    var option = args[i];
                    var most = option switch
                    {
                        "--token-budget" => long.MaxValue,
                        "--posting-time-limit" => RelatedWorkOptions.LongestTimeLimitSeconds,
                        _ => int.MaxValue,
                    };
                    if (!long.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number > most)
                    {
                        return await UsageErrorAsync(error, $"{option} needs a whole number from 1 to {most.ToString(CultureInfo.InvariantCulture)}, not '{args[i]}'.");
                    }

                    liveLimitsGiven = true;
                    switch (option)
                    {
                        case "--max-output-tokens":
                            maxOutputTokens = (int)number;
                            break;
                        case "--posting-output-tokens":
                            matchOptions.RelatedWork.MaxOutputTokens = (int)number;
                            break;
                        case "--posting-time-limit":
                            matchOptions.RelatedWork.TimeLimitSeconds = (int)number;
                            break;
                        default:
                            tokenBudget = number;
                            break;
                    }

                    break;
                default:
                    return await UsageErrorAsync(error, $"Unknown or incomplete option '{args[i]}'.");
            }
        }

        if (knowledgePath is null || suitePath is null)
        {
            return await UsageErrorAsync(error, "Both --knowledge and --suite are required.");
        }

        if (live && string.IsNullOrWhiteSpace(model))
        {
            return await UsageErrorAsync(error, "--live needs --model, such as --model claude-opus-5-5.");
        }

        if (!live && ((model ?? effort ?? instructionsPath ?? searchModelPath) is not null || liveLimitsGiven || tuning))
        {
            return await UsageErrorAsync(error, "--model, --effort, --search-model, --tuning, --instructions, --max-output-tokens, --posting-output-tokens, --posting-time-limit and --token-budget only apply with --live.");
        }

        model = model?.Trim();

        KnowledgeBase knowledge;
        EvalSuite suite;
        string? instructions = null;
        try
        {
            knowledge = await new FileKnowledgeStore(knowledgePath).LoadAsync(cancellationToken);
            suite = await EvalSuiteFile.LoadAsync(suitePath, knowledge, cancellationToken);
            if (instructionsPath is not null)
            {
                instructions = File.Exists(instructionsPath)
                    ? await File.ReadAllTextAsync(instructionsPath, cancellationToken)
                    : throw new EvalSuiteException($"Instructions file '{instructionsPath}' does not exist.");
            }
        }
        catch (Exception ex) when (ex is KnowledgeLoadException or EvalSuiteException)
        {
            await error.WriteLineAsync(ex.Message);
            return InvalidInput;
        }

        if (seedsPath is not null)
        {
            // Experiment for #167: each seeded draft, with the evidence lines a real model writes for it.
            var seedModel = modelFactory(new LiveModelSettings(model!, effort, maxOutputTokens));
            var seeds = JsonSerializer.Deserialize<List<QuoteSeed>>(await File.ReadAllTextAsync(seedsPath, cancellationToken), Json)!;
            for (var run = 1; run <= repeat; run++)
            {
                // Each seed is its own chat, so a few at a time change nothing but the wait.
                foreach (var batch in seeds.Chunk(8))
                {
                    var results = await Task.WhenAll(batch.Select(seed => QuoteSeeds.RunAsync(
                        seed, seedModel, knowledge, new RunTokenBudget(tokenBudget), new InMemoryConversationLog(TimeSpan.FromDays(1)), seedMode, cancellationToken)));
                    foreach (var result in results)
                    {
                        await output.WriteLineAsync("SEED " + JsonSerializer.Serialize(new { run, result }, OneLine));
                    }
                }
            }

            return Success;
        }

        if (only is not null)
        {
            suite = suite with
            {
                Cases = suite.Cases.Where(c => c.Name.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList(),
                Postings = suite.Postings.Where(p => p.Name.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList(),
            };
            if (suite.Cases.Count == 0 && suite.Postings.Count == 0)
            {
                return await UsageErrorAsync(error, $"No case or posting name contains '{only}'.");
            }
        }

        if (tuning)
        {
            suite = suite with { Postings = suite.Postings.Where(p => !p.HeldBack).ToList() };
            if (suite.Cases.Count == 0 && suite.Postings.Count == 0)
            {
                return await UsageErrorAsync(error, "Every posting is held back, and --tuning leaves those out, so there is nothing to run.");
            }
        }

        var recordResults = new RecordEvaluator(new RecordQueries(knowledge)).Run(suite);
        if (recordResults.Count > 0)
        {
            const string Tier1 = "Tier 1 (deterministic)";
            await output.WriteLineAsync($"{Tier1}, {recordResults.Count} cases");
            foreach (var result in recordResults)
            {
                EvalReport.WriteCase(output, result);
            }

            EvalReport.WriteSummary(output, Tier1, recordResults);
        }

        if (suite.Postings.Count > 0 && !live)
        {
            await output.WriteLineAsync($"The {suite.Postings.Count} job postings fit the folder. They run with --live.");
        }

        IReadOnlyList<EvalCaseResult> liveResults = [];
        IReadOnlyList<EvalPostingResult> postingResults = [];
        List<EvalLimit> limits = [];
        if (live)
        {
            MiniLmEmbedder? embedder = null;
            try
            {
                IChatModel chatModel;
                RecordSearch? search = null;
                try
                {
                    chatModel = modelFactory(new LiveModelSettings(model!, effort, maxOutputTokens));

                    // A search that fails has to stop the eval here: a run without hints would measure something else.
                    if (searchModelPath is not null)
                    {
                        embedder = new MiniLmEmbedder(searchModelPath);
                        search = new RecordSearch(knowledge, embedder,
                            onFailure: ex => throw new InvalidOperationException("The local search failed.", ex));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FileNotFoundException or InvalidDataException)
                {
                    return await UsageErrorAsync(error, ex.Message);
                }

                const string Tier2 = "Tier 2 (live model)";

                // A budget for this run alone: it doesn't reset at midnight, and nothing is kept after the run ends.
                var guard = new RunTokenBudget(tokenBudget);
                var log = new InMemoryConversationLog(TimeSpan.FromDays(1));
                var options = new ChatOptions { ExtraInstructions = instructions, RecordQuotedEvidence = quotes, RecordSecondLook = secondLook, BreakDrafts = secondLook };
                var cases = LiveEvaluator.LiveCases(suite).Count();
                if (cases > 0 || suite.Postings.Count == 0)
                {
                    await output.WriteLineAsync();
                    await output.WriteLineAsync($"{Tier2}, {cases} cases with {model}");
                    var evaluator = new LiveEvaluator(chatModel, knowledge, guard, log, options, search);
                    for (var run = 1; run <= repeat; run++)
                    {
                        liveResults = await evaluator.RunAsync(suite, result =>
                        {
                            EvalReport.WriteCase(output, result);
                            output.WriteLine("CASE " + JsonSerializer.Serialize(
                                new { run, quotes, name = result.Case.Name, question = result.Case.Question?.Text, result.Passed, result.Failures, result.Answer, result.Usage, result.Verdicts, result.SecondLooks }, OneLine));
                        }, cancellationToken);
                    }

                    EvalReport.WriteSummary(output, Tier2, liveResults);
                }

                if (suite.Postings.Count > 0)
                {
                    await output.WriteLineAsync();
                    await output.WriteLineAsync($"{Tier2}, {suite.Postings.Count} job postings with {model}");
                    var evaluator = new PostingEvaluator(chatModel, knowledge, guard, log, options, matchOptions, search);
                    postingResults = await evaluator.RunAsync(suite, tuning, result => EvalReport.WritePosting(output, result), cancellationToken);
                    var heldBack = postingResults.Where(r => r.Posting.HeldBack).ToList();
                    limits.AddRange(WriteLimits(output, "Job postings", postingResults));
                    if (heldBack.Count > 0)
                    {
                        limits.AddRange(WriteLimits(output, "Job postings that are held back", heldBack));
                    }
                }
            }
            finally
            {
                embedder?.Dispose();
            }
        }

        if (jsonPath is not null)
        {
            await WriteJsonAsync(jsonPath, recordResults, live ? liveResults : null, postingResults, limits, cancellationToken);
            await output.WriteLineAsync($"Wrote {jsonPath}");
        }

        return recordResults.Concat(liveResults).All(r => r.Passed) && limits.TrueForAll(l => l.Kept) ? Success : CasesFailed;
    }

    private static IReadOnlyList<EvalLimit> WriteLimits(TextWriter output, string title, IReadOnlyList<EvalPostingResult> results)
    {
        var limits = PostingScore.Limits(results);
        EvalReport.WriteLimits(output, title, limits);
        return limits;
    }

    /// <summary>The live tier's model: the Anthropic adapter the chat API uses, with the key from ANTHROPIC_API_KEY.</summary>
    public static IChatModel AnthropicModel(LiveModelSettings settings)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
        {
            throw new InvalidOperationException("Set the ANTHROPIC_API_KEY environment variable for --live.");
        }

        if (settings.Effort is { } effort)
        {
            AnthropicChatModel.ParseEffort(effort);
        }

        return new AnthropicChatModel(new AnthropicClient(), new AnthropicChatModelOptions
        {
            Model = settings.Model,
            Effort = settings.Effort,
            MaxOutputTokens = settings.MaxOutputTokens,
        });
    }

    private static readonly JsonSerializerOptions OneLine = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task WriteJsonAsync(
        string path,
        IReadOnlyList<EvalCaseResult> record,
        IReadOnlyList<EvalCaseResult>? live,
        IReadOnlyList<EvalPostingResult> postings,
        List<EvalLimit> limits,
        CancellationToken cancellationToken)
    {
        static object? Usage(LiveUsage? u) => u is null ? null
            : new { modelCalls = u.ModelCalls, toolCalls = u.ToolCalls, inputTokens = u.InputTokens, outputTokens = u.OutputTokens, seconds = Math.Round(u.Elapsed.TotalSeconds, 1) };

        static object Shape(EvalCaseResult r) => new
        {
            name = r.Case.Name,
            group = r.Case.Group,
            passed = r.Passed,
            failures = r.Failures,
            answer = r.Answer,
            usage = Usage(r.Usage),
        };

        static object PostingShape(EvalPostingResult r) => new
        {
            name = r.Posting.Name,
            heldBack = r.Posting.HeldBack,
            run = r.Run,
            backwards = r.Backwards,
            errors = r.Errors,
            lines = r.Lines.Select(l => new { text = l.Line.Text, kind = l.Line.Kind, failure = l.Failure, rows = l.Rows, unlisted = l.Unlisted }),
            usage = Usage(r.Usage),
        };

        var report = new
        {
            tier1 = record.Select(Shape),
            tier2 = live?.Select(Shape),
            postings = postings.Count == 0 ? null : postings.Select(PostingShape),
            limits = limits.Count == 0 ? null : limits,
        };

        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, Json), cancellationToken);
    }

    private static async Task<int> UsageErrorAsync(TextWriter error, string message)
    {
        await error.WriteLineAsync(message);
        await error.WriteLineAsync("Run with --help for usage.");
        return UsageError;
    }
}
