using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Checks that a suite fits its knowledge folder before it runs: every case has one target, and every FAQ entry,
/// declined topic, small-talk reply and project it names exists. A typo in a suite then fails with a clear message
/// instead of looking like a broken lookup.
/// </summary>
public static class EvalSuiteValidator
{
    public static IReadOnlyList<string> Validate(EvalSuite suite, KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(knowledge);
        var issues = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projectIds = knowledge.Projects.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);

        if (suite.Cases.Count == 0)
        {
            issues.Add("The suite has no cases.");
        }

        for (var i = 0; i < suite.Cases.Count; i++)
        {
            var c = suite.Cases[i];
            var where = string.IsNullOrWhiteSpace(c.Name) ? $"cases[{i}]" : $"cases[{i}] '{c.Name}'";
            void Add(string message) => issues.Add($"{where}: {message}");

            if (string.IsNullOrWhiteSpace(c.Name))
            {
                Add("needs a name.");
            }
            else if (!names.Add(c.Name.Trim()))
            {
                Add("has the same name as an earlier case.");
            }

            var targets = new object?[] { c.Question, c.Skill, c.Project, c.Requirements }.Count(t => t is not null);
            if (targets != 1)
            {
                Add("needs exactly one of question, skill, project or requirements.");
            }

            if (c.Question is { } q)
            {
                if (string.IsNullOrWhiteSpace(q.Text))
                {
                    Add("has an empty question.");
                }

                if (q.Route != QuestionRoute.Record && string.IsNullOrWhiteSpace(q.Entry))
                {
                    Add($"route {EvalLookups.Name(q.Route)} needs an entry.");
                }
                else if (q.Entry is { } entry && EvalLookups.EntryReply(knowledge, q.Route, entry) is null)
                {
                    Add(q.Route == QuestionRoute.Record
                        ? "route record takes no entry."
                        : $"no {Describe(q.Route)} named '{entry}'.");
                }
            }

            if (c.Live is { } live)
            {
                if (c.Question is null)
                {
                    Add("live checks need a question.");
                }
                else if (live.Answer.Contains(AnswerKind.Entry) && c.Question.Route == QuestionRoute.Record)
                {
                    Add("live answer 'entry' needs a route with an entry.");
                }

                if (live.MaxWords is < 1 || live.MaxToolCalls is < 0 || live.MaxModelCalls is < 0)
                {
                    Add("maxWords must be at least 1, and maxToolCalls and maxModelCalls at least 0.");
                }
            }

            if (c.Skill is { } s)
            {
                if (string.IsNullOrWhiteSpace(s.Query))
                {
                    Add("has an empty skill.");
                }

                foreach (var id in s.Projects.Where(id => !projectIds.Contains(id)))
                {
                    Add($"no project with id '{id}'.");
                }
            }

            if (c.Project is { } p && string.IsNullOrWhiteSpace(p.Query))
            {
                Add("has an empty project.");
            }

            if (c.Project is { Id: { } projectId } && !projectIds.Contains(projectId))
            {
                Add($"no project with id '{projectId}'.");
            }

            if (c.Requirements is { } r
                && (r.Requirements.Count == 0 || r.Requirements.Count != r.Statuses.Count || r.Requirements.Any(string.IsNullOrWhiteSpace)))
            {
                Add("needs non-empty requirements and one status for each.");
            }
        }

        return issues;
    }

    private static string Describe(QuestionRoute route) => route switch
    {
        QuestionRoute.SmallTalk => "small-talk reply",
        QuestionRoute.Declined => "declined topic",
        _ => "FAQ entry",
    };
}
