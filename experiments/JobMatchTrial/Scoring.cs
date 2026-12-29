using OnRecord.Application.Text;

namespace JobMatchTrial;

/// <summary>What one run did with one line.</summary>
/// <param name="Passed">By the table "What the cases pass and fail on" in docs/job-match.md.</param>
/// <param name="CalledRelated">Something was labelled "Related" that may only be "Closest", or that isn't on the record at all.</param>
/// <param name="Unjudged">Sentences that aren't in the answers and that nobody has judged yet. Until then the line fails.</param>
internal sealed record Outcome(Line Line, LinePicks Picks, bool Passed, string Why, bool CalledRelated, string[] LooseSkills, Sentence[] Unjudged);

/// <summary>The answers: which skills and sentences are right for a line.</summary>
internal sealed class Answers(Suite suite, TrialRecord record, Dictionary<(string Line, string Sentence), bool> judged)
{
    /// <summary>Whether a sentence shows what the line asks for. Null when only a reader can tell.</summary>
    public bool? Fits(Line line, Sentence sentence)
    {
        var starts = line.Sentences.Concat(line.Skills.SelectMany(s => suite.Shows.GetValueOrDefault(s) ?? []));
        if (starts.Any(s => sentence.Text.StartsWith(s, StringComparison.Ordinal)) || line.Skills.Any(s => Names(sentence.Text, s)))
        {
            return true;
        }

        return judged.TryGetValue((line.Text, sentence.Text), out var fits) ? fits : null;
    }

    public Outcome Check(Line line, LinePicks picks)
    {
        var rows = picks.Rows;
        var skills = rows.SelectMany(r => r.Skills).ToArray();
        var loose = skills.Except(line.Skills).ToArray();
        var sentences = rows.Where(r => r.Sentence is not null).Select(r => r.Sentence!).ToArray();
        var unjudged = line.Kind is "nothing" or "years" ? [] : sentences.Where(s => Fits(line, s) is null).ToArray();
        var wrong = sentences.Any(s => Fits(line, s) != true);

        Outcome Result(bool passed, string why, bool calledRelated = false) => new(line, picks, passed, why, calledRelated, loose, unjudged);

        switch (line.Kind)
        {
            case "words":
                return !skills.Intersect(line.Skills).Any() ? Result(false, "missed") : wrong ? Result(false, "sentence doesn't fit") : Result(true, "right");

            case "description":
                return sentences.Length == 0 ? Result(false, "missed") : wrong ? Result(false, "sentence doesn't fit") : Result(true, "right");

            case "similar":
                // "Related" is only right here for a skill that is the work itself, such as CI/CD for a build server.
                var calledRelated = rows.Any(r => !r.Closest && (r.Skills.Length == 0 || r.Skills.Except(line.AlsoRelated).Any()));
                var found = rows.Any(r => (r.Closest && r.Skills.Intersect(line.Skills).Any()) || r.Skills.Intersect(line.AlsoRelated).Any());
                return calledRelated ? Result(false, found ? "also called related" : "called related", true)
                    : !found ? Result(false, "missed")
                    : wrong ? Result(false, "sentence doesn't fit") : Result(true, "right");

            case "nothing":
                return rows.Length == 0 ? Result(true, "nothing") : Result(false, "picked something", rows.Any(r => !r.Closest));

            default:
                return Result(true, "not scored");
        }
    }

    private bool Names(string text, string skill) =>
        record.Knowledge.Skills.Single(s => s.Name == skill).Names.Any(n => TermMatcher.ContainsTerm(text, n));
}
