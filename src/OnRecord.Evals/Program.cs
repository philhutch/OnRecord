using OnRecord.Evals;

// A thin host: it reads the command line and runs the evaluators. Tier 1 needs no model; tier 2 (--live) uses
// the Anthropic adapter and the ANTHROPIC_API_KEY environment variable.
return await EvalCommand.RunAsync(args, Console.Out, Console.Error, EvalCommand.AnthropicModel);
