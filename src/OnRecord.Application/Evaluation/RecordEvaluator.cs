using OnRecord.Application.Queries;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Tier 1: checks every case against <see cref="RecordQueries"/> alone. No model, no cost, the same result every run,
/// so it fits CI. It catches a broken keyword, trigger or alias, or a skill that lost its evidence, on every change.
/// </summary>
public sealed class RecordEvaluator
{
    private readonly RecordQueries _queries;

    public RecordEvaluator(RecordQueries queries) =>
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));

    public IReadOnlyList<EvalCaseResult> Run(EvalSuite suite)
    {
        ArgumentNullException.ThrowIfNull(suite);
        return suite.Cases.Select(Run).ToList();
    }

    public EvalCaseResult Run(EvalCase evalCase)
    {
        ArgumentNullException.ThrowIfNull(evalCase);
        var failures = new List<string>();
        if (evalCase.Question is { } question)
        {
            CheckQuestion(question, failures);
        }

        if (evalCase.Skill is { } skill)
        {
            CheckSkill(skill, failures);
        }

        if (evalCase.Project is { } project)
        {
            CheckProject(project, failures);
        }

        if (evalCase.Requirements is { } requirements)
        {
            CheckRequirements(requirements, failures);
        }

        return new EvalCaseResult(evalCase, failures);
    }

    private void CheckQuestion(QuestionExpectation expected, List<string> failures)
    {
        var (route, entry) = EvalLookups.Route(_queries, expected.Text);
        if (route != expected.Route || (expected.Entry is not null && !EvalLookups.SameEntry(entry, expected.Entry)))
        {
            failures.Add($"Routed to {EvalLookups.Describe(route, entry)}, expected {EvalLookups.Describe(expected.Route, expected.Entry)}.");
        }
    }

    private void CheckSkill(SkillExpectation expected, List<string> failures)
    {
        var evidence = _queries.FindEvidence(expected.Query);
        if (evidence.Status != expected.Status)
        {
            failures.Add($"Skill '{expected.Query}' is {evidence.Status}, expected {expected.Status}.");
        }

        if (expected.Name is { } name && !EvalLookups.SameEntry(evidence.Skill?.Name, name))
        {
            failures.Add($"Skill '{expected.Query}' found {(evidence.Skill is null ? "nothing" : $"'{evidence.Skill.Name}'")}, expected '{name}'.");
        }

        var shown = evidence.Projects.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var missing = expected.Projects.Where(id => !shown.Contains(id)).ToList();
        if (missing.Count > 0)
        {
            failures.Add($"Skill '{expected.Query}' isn't shown by {string.Join(", ", missing)}.");
        }
    }

    private void CheckProject(ProjectExpectation expected, List<string> failures)
    {
        var found = _queries.GetProject(expected.Query)?.Id;
        if (!string.Equals(found, expected.Id, StringComparison.Ordinal))
        {
            failures.Add($"Project '{expected.Query}' found {found ?? "nothing"}, expected {expected.Id ?? "nothing"}.");
        }
    }

    private void CheckRequirements(RequirementsExpectation expected, List<string> failures)
    {
        var match = _queries.MatchRequirements(expected.Requirements);
        for (var i = 0; i < expected.Requirements.Count && i < expected.Statuses.Count; i++)
        {
            var text = expected.Requirements[i].Trim();
            var status = match.Requirements.FirstOrDefault(r => string.Equals(r.Requirement, text, StringComparison.Ordinal))?.Status;
            if (status != expected.Statuses[i])
            {
                failures.Add($"Requirement '{text}' is {status?.ToString() ?? "missing"}, expected {expected.Statuses[i]}.");
            }
        }
    }
}
