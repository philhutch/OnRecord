using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Evaluation;

/// <summary>Holds what a run shows for a posting's lines against the cases, by the table in docs/evaluation.md ("Job postings").</summary>
public sealed class PostingScore
{
    private readonly Dictionary<string, Skill> _skills;
    private readonly RecordQueries _queries;

    public PostingScore(KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _skills = knowledge.Skills.ToDictionary(s => s.Name, StringComparer.Ordinal);
        _queries = new RecordQueries(knowledge);
    }

    public EvalLineResult Check(EvalPostingLine line, IReadOnlyList<RelatedRow>? rows, IReadOnlySet<string>? demoted = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        var hasExpectedMatch = _queries.MatchLine(line.Text).Places
            .Select(p => p.Skill)
            .Distinct(StringComparer.Ordinal)
            .Any(s => line.Kind != EvalLineKind.Similar || !line.Skills.Contains(s));
        if (rows is null)
        {
            return new EvalLineResult(line, null, "the chat model didn't get to it", CalledRelated: false, 0, [])
            {
                HasExpectedMatch = hasExpectedMatch,
            };
        }

        // A role without a sentence is the answer to a line about years, and nothing else.
        var roles = rows.Where(r => r is { Skills.Count: 0, Quote: null }).SelectMany(r => r.Sources).ToList();
        var work = rows.Where(r => r.Skills.Count > 0 || r.Quote is not null).ToList();
        var related = work.Where(r => r.Link == RelatedLink.Related).ToList();
        var closest = work.Where(r => r.Link == RelatedLink.Closest).SelectMany(r => r.Skills).ToList();
        var sentences = work.Select(r => r.Quote).OfType<string>().ToList();

        // Work can come as two rows, the skills and a sentence from elsewhere, so they are looked at together.
        var relatedSkills = related.SelectMany(r => r.Skills).ToList();
        var calledRelated = line.Kind switch
        {
            EvalLineKind.Similar => related.Count > 0 && (relatedSkills.Count == 0 || relatedSkills.Except(line.AlsoRelated).Any()),
            EvalLineKind.Nothing => related.Count > 0 || roles.Count > 0,
            _ => false,
        };

        var unfitSentences = sentences.Where(s => !Fits(line, s)).ToList();
        var skills = relatedSkills.Concat(closest).ToList();
        string[] unlisted =
        [
            .. skills.Where(s => !line.Skills.Contains(s) && !line.AlsoRelated.Contains(s) && !line.AlsoFine.Contains(s)),
            .. unfitSentences,
            .. roles.Where(r => !line.Roles.Contains(r.Id)).Select(r => r.Title),
        ];

        bool Picks(IEnumerable<string> picked, IEnumerable<string> right) => picked.Intersect(right, StringComparer.Ordinal).Any();
        var unexpectedDemoted = demoted is not null && demoted.Any(s => line.Kind != EvalLineKind.Similar || !line.Skills.Contains(s));
        var failure = line.Kind switch
        {
            EvalLineKind.Years when roles.Count > 0 =>
                unexpectedDemoted ? "moved a matched skill to closest"
                : roles.Count(r => line.Roles.Contains(r.Id)) >= Math.Min(line.Roles.Count, RelatedPicks.RolesPerLine) ? null : "not all of the jobs",

            // Only a line that lists a skill also asks for years of a part of a job, such as leading. That part is then an answer too.
            EvalLineKind.Years when !Picks(skills, line.Skills) && (line.Skills.Count == 0 || sentences.Count == 0) => "missed",
            EvalLineKind.Nothing => rows.Count == 0 ? null : "something was picked",
            EvalLineKind.Similar when calledRelated => "called related",
            EvalLineKind.OtherWords when !Picks(skills, line.Skills) => "missed",
            EvalLineKind.Similar when !Picks(closest, line.Skills) && !Picks(skills, line.AlsoRelated) => "missed",
            EvalLineKind.Description when sentences.Count == 0 => "missed",
            _ when unexpectedDemoted => "moved a matched skill to closest",

            // A visitor reads the sentence as the reason, so a wrong one spoils the line.
            _ => unfitSentences.Count > 0 ? "the sentence isn't listed as fitting" : null,
        };
        return new EvalLineResult(line, rows, failure, calledRelated, skills.Count + sentences.Count + roles.Count, unlisted)
        {
            HasExpectedMatch = hasExpectedMatch,
            MovedExpectedMatch = unexpectedDemoted,
        };
    }

    /// <summary>The limits over all of the runs. A kind of line that the postings don't have gets none.</summary>
    public static IReadOnlyList<EvalLimit> Limits(IReadOnlyList<EvalPostingResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var lines = results.SelectMany(r => r.Lines).ToList();
        List<EvalLineResult> Of(EvalLineKind kind) => [.. lines.Where(l => l.Line.Kind == kind)];
        static int Passed(List<EvalLineResult> of) => of.Count(l => l.Failure is null);
        var (words, description, similar, nothing, years) = (Of(EvalLineKind.OtherWords), Of(EvalLineKind.Description), Of(EvalLineKind.Similar), Of(EvalLineKind.Nothing), Of(EvalLineKind.Years));
        var expectedMatches = lines.Where(l => l.HasExpectedMatch).ToList();
        var shown = lines.Sum(l => l.Shown);
        EvalLimit[] limits =
        [
            AtLeast("In other words on record: the right skill", Passed(words), words.Count, 9, 10),
            AtLeast("Only in a description: a sentence that fits", Passed(description), description.Count, 9, 10),
            AtLeast("Similar on record: the right skill as closest", Passed(similar), similar.Count, 8, 10),
            AtMost("Similar on record, but called related", similar.Count(l => l.CalledRelated), similar.Count, 1, 10),
            AtMost("Nothing on record, but something was picked", nothing.Count(l => l.Rows is { Count: > 0 }), nothing.Count, 2, 10),
            AtMost("Nothing on record, but something was called related", nothing.Count(l => l.CalledRelated), nothing.Count, 1, 30),
            AtMost("Matched on record, but moved to closest", expectedMatches.Count(l => l.MovedExpectedMatch), expectedMatches.Count, 1, 30),
            AtLeast("Asks for years: every job that fits, up to three", Passed(years), years.Count, 8, 10),
            AtLeast("Fits its line, of everything shown", shown - lines.Sum(l => l.Unlisted.Count), shown, 8, 10),
            AtLeast("Postings with every line looked at in time", results.Count(r => r.Complete), results.Count, 19, 20),
        ];
        return [.. limits.Where(l => l.Of > 0)];
    }

    private static EvalLimit AtLeast(string name, int count, int of, int part, int whole) =>
        new(name, count, of, AtLeast: true, ((of * part) + whole - 1) / whole);

    private static EvalLimit AtMost(string name, int count, int of, int part, int whole) =>
        new(name, count, of, AtLeast: false, of * part / whole);

    private bool Fits(EvalPostingLine line, string sentence) =>
        line.Sentences.Any(start => sentence.StartsWith(start, StringComparison.Ordinal))
        || line.Skills.Any(name => RecordQueries.MentionsSkill(sentence, _skills[name]));
}
