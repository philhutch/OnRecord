using OnRecord.Application.JobMatch;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Queries;
using OnRecord.Application.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>
/// Checks that a suite fits its knowledge folder before it runs: every case has one target, and every FAQ entry,
/// declined topic, small-talk reply, project, skill, role and sentence it names exists. A typo in a suite then fails with a
/// clear message instead of looking like a broken lookup or a wrong pick.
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
        var roleIds = knowledge.Roles.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        if (suite.Cases.Count == 0 && suite.Postings.Count == 0)
        {
            issues.Add("The suite has no cases and no postings.");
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

                if (live.Language is not null && !LanguageTags.TryNormalize(live.Language, out _))
                {
                    Add($"live.language '{live.Language}' is not a supported language tag.");
                }

                foreach (var sourceId in live.Sources.Where(id => !projectIds.Contains(id) && !roleIds.Contains(id)))
                {
                    Add($"live.sources: no project or role with id '{sourceId}'.");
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

        if (suite.Postings.Count > 0 || suite.Shows.Count > 0)
        {
            ValidatePostings(suite, knowledge, issues);
        }

        return issues;
    }

    private static void ValidatePostings(EvalSuite suite, KnowledgeBase knowledge, List<string> issues)
    {
        var postings = suite.Postings;
        var queries = new RecordQueries(knowledge);
        var skills = knowledge.Skills.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var roles = knowledge.Roles.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var sentences = RecordSentences.Of(knowledge);

        // Every sentence starts with nothing, so an empty one would let any pick pass.
        IEnumerable<string> IssuesWith(IEnumerable<string> starts) => starts
            .Where(start => string.IsNullOrWhiteSpace(start) || !sentences.Any(s => s.Text.StartsWith(start, StringComparison.Ordinal)))
            .Select(start => string.IsNullOrWhiteSpace(start) ? "a sentence can't be empty." : $"no sentence on record starts with '{start}'.");

        foreach (var (skill, starts) in suite.Shows)
        {
            issues.AddRange((skills.ContainsKey(skill) ? [] : new[] { $"no skill named '{skill}'." }).Concat(IssuesWith(starts)).Select(issue => $"shows '{skill}': {issue}"));
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < postings.Count; i++)
        {
            var posting = postings[i];
            var where = string.IsNullOrWhiteSpace(posting.Name) ? $"postings[{i}]" : $"postings[{i}] '{posting.Name}'";
            if (string.IsNullOrWhiteSpace(posting.Name) || !names.Add(posting.Name.Trim()))
            {
                issues.Add($"{where}: needs a name of its own.");
            }

            if (posting.Lines.Count == 0)
            {
                issues.Add($"{where}: needs lines.");
                continue;
            }

            foreach (var line in posting.Lines)
            {
                void Add(string message) => issues.Add($"{where}, '{line.Text}': {message}");
                foreach (var skill in line.Skills.Concat(line.AlsoRelated).Concat(line.AlsoFine).Where(s => !skills.ContainsKey(s)))
                {
                    Add($"no skill named '{skill}'.");
                }

                foreach (var role in line.Roles.Where(r => !roles.Contains(r)))
                {
                    Add($"no role with id '{role}'.");
                }

                foreach (var issue in IssuesWith(line.Sentences.Except(line.Skills.SelectMany(s => suite.Shows.GetValueOrDefault(s) ?? []))))
                {
                    Add(issue);
                }

                foreach (var product in line.Products)
                {
                    if (!TermMatcher.ContainsTerm(line.Text, product))
                    {
                        Add($"doesn't name '{product}'.");
                    }
                    else if (queries.FindEvidence(product).Status != EvidenceStatus.NotOnRecord)
                    {
                        Add($"'{product}' is on record, so finding it proves nothing.");
                    }
                }

                var (complete, needs) = line.Kind switch
                {
                    EvalLineKind.OtherWords => (line.Skills.Count > 0, "skills"),
                    EvalLineKind.Description => (line.Sentences.Count > 0, "sentences"),
                    EvalLineKind.Similar => (line.Skills.Count > 0 && line.Products.Count > 0, "skills and products"),
                    EvalLineKind.Nothing => (line.Skills.Concat(line.AlsoRelated).Concat(line.AlsoFine).Concat(line.Sentences).Concat(line.Roles).Any() is false, "no answers"),
                    _ => (line.Roles.Count > 0, "roles"),
                };
                if (!complete)
                {
                    Add($"a line of this kind needs {needs}.");
                }

                // Its own words would show it, and a pick of it would be dropped, except on a similar line where a general name or
                // another product's name matched it and the chat model has to show it as closest instead.
                if (line.Kind != EvalLineKind.Similar)
                {
                    var named = queries.MatchLine(line.Text).Places.Select(p => p.Skill).ToHashSet(StringComparer.Ordinal);
                    foreach (var skill in line.Skills.Where(named.Contains))
                    {
                        Add($"names '{skill}' itself, so that can't be the related work.");
                    }
                }
            }

            var read = PostingReader.Read(PostingEvaluator.TextOf(posting.Lines), text => queries.SkillsNamedIn(text).Count > 0);

            // The picks are scored by the place of their line. One that is read as part of another, or left out because it is there twice, would
            // move all of those after it.
            var unmatched = read.Requirements.Select(r => r.Text).ToList();
            foreach (var line in posting.Lines.Where(l => !unmatched.Remove(l.Text)))
            {
                issues.Add($"{where}, '{line.Text}': isn't read as a requirement line of its own.");
            }
        }
    }

    private static string Describe(QuestionRoute route) => route switch
    {
        QuestionRoute.SmallTalk => "small-talk reply",
        QuestionRoute.Declined => "declined topic",
        _ => "FAQ entry",
    };
}
