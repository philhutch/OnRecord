using System.Globalization;
using OnRecord.Application.JobMatch.Related;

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

        // A look that passed is the usual case and says nothing new.
        if (result.SecondLook is { } look and not "passed")
        {
            line += $"  second look: {look.Replace('_', ' ')}";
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

    /// <summary>
    /// One run of a posting, with every line and everything it shows, because a limit that is kept says nothing about how the picks read.
    /// A "?" is before a pick that the case doesn't list.
    /// </summary>
    public static void WritePosting(TextWriter output, EvalPostingResult result)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(result);
        var usage = result.Usage;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  {result.Posting.Name}, run {result.Run}{(result.Backwards ? ", backwards" : "")}  ({usage.ModelCalls} model calls, {usage.InputTokens:N0} in / {usage.OutputTokens:N0} out tokens, {usage.Elapsed.TotalSeconds:0.0}s)"));
        foreach (var error in result.Errors)
        {
            output.WriteLine($"        {error}");
        }

        foreach (var line in result.Lines)
        {
            output.WriteLine($"    {(line.Failure is null ? "ok  " : "MISS")}  {line.Line.Text}{(line.Failure is null ? "" : $": {line.Failure}")}");
            string Marked(string pick) => line.Unlisted.Contains(pick) ? $"? {pick}" : pick;
            foreach (var row in line.Rows ?? [])
            {
                var quote = row.Quote is null ? "" : $"\"{Marked(row.Quote)}\"";

                // The first project says enough about a skill. Jobs are the pick itself, so all of them count.
                var isJobs = row.Quote is null && row.Skills.Count == 0;
                var sources = isJobs ? row.Sources.Select(s => Marked(s.Title)) : row.Sources.Take(1).Select(s => s.Title);
                var source = row.Sources.Count == 0 ? "" : $"[{string.Join("; ", sources)}]";
                var parts = new[] { string.Join(", ", row.Skills.Select(Marked)), quote, source }.Where(p => p.Length > 0);
                output.WriteLine($"            {(row.Link == RelatedLink.Related ? "related" : "closest")}: {string.Join("  ", parts)}");
            }
        }
    }

    /// <summary>The limits, over all postings and, when some are held back, over those as well.</summary>
    public static void WriteLimits(TextWriter output, string title, IReadOnlyList<EvalLimit> limits)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(limits);
        output.WriteLine($"{title}: {limits.Count(l => l.Kept)} of {limits.Count} limits kept");
        foreach (var limit in limits)
        {
            output.WriteLine($"  {(limit.Kept ? "PASS" : "FAIL")}  {limit.Name}: {limit.Count} of {limit.Of} (at {(limit.AtLeast ? "least" : "most")} {limit.Needed})");
        }
    }
}
