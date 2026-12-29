using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Anthropic;
using OnRecord.Application.Evaluation;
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
        use case with a real model. It spends credits and reads the key from ANTHROPIC_API_KEY.

        Options:
          --knowledge <folder>       The knowledge folder to test.
          --suite <file>             The eval suite (YAML). See docs/evaluation.md.
          --only <text>              Run only the cases whose name contains this text.
          --json <file>              Also write the results as JSON.
          --live                     Run tier 2 as well.
          --model <id>               Tier 2: the Claude model id, such as claude-opus-5-5. Required with --live.
          --effort <level>           Tier 2: optional effort (low, medium, high, xhigh, max).
          --max-output-tokens <n>    Tier 2: most tokens in one model reply. Default: 4096, as the chat API.
          --search-model <folder>    Tier 2: also use the chat's local search, with the model in this folder.
                                     See docs/search.md.
          --instructions <file>      Tier 2: your Chat:ExtraInstructions, so the eval uses your site's wording rules.
          --token-budget <n>         Tier 2: stop spending after this many tokens in all. Default: 1000000.
          --help                     Show this help.

        Exit codes: 0 every case passed, 1 a case failed, 2 a usage error, 3 the folder or suite is invalid.
        """;

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<LiveModelSettings, IChatModel> modelFactory,
        CancellationToken cancellationToken = default)
    {
        string? knowledgePath = null, suitePath = null, only = null, jsonPath = null, model = null, effort = null, instructionsPath = null, searchModelPath = null;
        var live = false;
        var maxOutputTokens = new AnthropicChatModelOptions().MaxOutputTokens;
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
                case "--max-output-tokens" or "--token-budget" when i + 1 < args.Length:
                    var option = args[i];
                    if (!long.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1
                        || (option == "--max-output-tokens" && number > int.MaxValue))
                    {
                        return await UsageErrorAsync(error, $"{option} needs a positive whole number, not '{args[i]}'.");
                    }

                    liveLimitsGiven = true;
                    if (option == "--max-output-tokens")
                    {
                        maxOutputTokens = (int)number;
                    }
                    else
                    {
                        tokenBudget = number;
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

        if (!live && ((model ?? effort ?? instructionsPath ?? searchModelPath) is not null || liveLimitsGiven))
        {
            return await UsageErrorAsync(error, "--model, --effort, --search-model, --instructions, --max-output-tokens and --token-budget only apply with --live.");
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

        if (only is not null)
        {
            suite = new EvalSuite(suite.Cases.Where(c => c.Name.Contains(only, StringComparison.OrdinalIgnoreCase)).ToList());
            if (suite.Cases.Count == 0)
            {
                return await UsageErrorAsync(error, $"No case name contains '{only}'.");
            }
        }

        const string Tier1 = "Tier 1 (deterministic)";
        await output.WriteLineAsync($"{Tier1}, {suite.Cases.Count} cases");
        var recordResults = new RecordEvaluator(new RecordQueries(knowledge)).Run(suite);
        foreach (var result in recordResults)
        {
            EvalReport.WriteCase(output, result);
        }

        EvalReport.WriteSummary(output, Tier1, recordResults);

        IReadOnlyList<EvalCaseResult> liveResults = [];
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
                var cases = LiveEvaluator.LiveCases(suite).Count();
                await output.WriteLineAsync();
                await output.WriteLineAsync($"{Tier2}, {cases} cases with {model}");

                // A budget for this run alone: it doesn't reset at midnight, and nothing is kept after the run ends.
                var guard = new RunTokenBudget(tokenBudget);
                var options = new ChatOptions { ExtraInstructions = instructions };
                var evaluator = new LiveEvaluator(chatModel, knowledge, guard, new InMemoryConversationLog(TimeSpan.FromDays(1)), options, search);
                liveResults = await evaluator.RunAsync(suite, result => EvalReport.WriteCase(output, result), cancellationToken);
                EvalReport.WriteSummary(output, Tier2, liveResults);
            }
            finally
            {
                embedder?.Dispose();
            }
        }

        if (jsonPath is not null)
        {
            await WriteJsonAsync(jsonPath, recordResults, live ? liveResults : null, cancellationToken);
            await output.WriteLineAsync($"Wrote {jsonPath}");
        }

        return recordResults.Concat(liveResults).All(r => r.Passed) ? Success : CasesFailed;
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

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static async Task WriteJsonAsync(
        string path, IReadOnlyList<EvalCaseResult> record, IReadOnlyList<EvalCaseResult>? live, CancellationToken cancellationToken)
    {
        static object Shape(EvalCaseResult r) => new
        {
            name = r.Case.Name,
            group = r.Case.Group,
            passed = r.Passed,
            failures = r.Failures,
            answer = r.Answer,
            usage = r.Usage is { } u
                ? new { modelCalls = u.ModelCalls, toolCalls = u.ToolCalls, inputTokens = u.InputTokens, outputTokens = u.OutputTokens, seconds = Math.Round(u.Elapsed.TotalSeconds, 1) }
                : null,
        };

        var report = new
        {
            tier1 = record.Select(Shape),
            tier2 = live?.Select(Shape),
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
