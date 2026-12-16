using System.Globalization;

namespace OnRecord.Application.Evaluation;

/// <summary>Writes a plain-text scorecard: one line per case, its failures under it, then totals.</summary>
public static class EvalReport
{
    public static void WriteCase(TextWriter output, EvalCaseResult result)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(result);
        var line = $"  {(result.Passed ? "PASS" : "FAIL")}  [{result.Case.Group}] {result.Case.Name}";
        if (result.Usage is { } usage)
        {
            line += string.Create(CultureInfo.InvariantCulture,
                $"  ({usage.ToolCalls.Count} tool calls, {usage.InputTokens:N0} in / {usage.OutputTokens:N0} out tokens, {usage.Elapsed.TotalSeconds:0.0}s)");
        }

        output.WriteLine(line);
        foreach (var failure in result.Failures)
        {
            output.WriteLine($"        {failure}");
        }

        if (!result.Passed && result.Answer is { } answer)
        {
            output.WriteLine($"        Answer: {EvalLookups.Normalize(answer)}");
        }
    }

    public static void WriteSummary(TextWriter output, string tier, IReadOnlyList<EvalCaseResult> results)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(results);
        var passed = results.Count(r => r.Passed);
        var summary = $"{tier}: {passed} of {results.Count} passed";
        var usages = results.Select(r => r.Usage).OfType<LiveUsage>().ToList();
        if (usages.Count > 0)
        {
            summary += string.Create(CultureInfo.InvariantCulture,
                $"; {usages.Sum(u => u.ModelCalls)} model calls, {usages.Sum(u => u.ToolCalls.Count)} tool calls, {usages.Sum(u => u.InputTokens):N0} in / {usages.Sum(u => u.OutputTokens):N0} out tokens");
        }

        var groups = results.GroupBy(r => r.Case.Group, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Key} {g.Count(r => r.Passed)}/{g.Count()}");
        output.WriteLine(summary);
        if (results.Count > 0)
        {
            output.WriteLine($"  By group: {string.Join(", ", groups)}");
        }
    }
}
