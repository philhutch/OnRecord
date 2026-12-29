using OnRecord.Application.Text;

namespace JobMatchTrial;

/// <summary>What one run did with one line.</summary>
/// <param name="Passed">By the table "What the cases pass and fail on" in docs/job-match.md.</param>
/// <param name="CalledRelated">Something was labelled "Related" that may only be "Closest", or that isn't on the record at all.</param>
/// <param name="Shown">How many skills, sentences and roles the line shows.</param>
/// <param name="Loose">Those of them that don't fit the line.</param>
/// <param name="Open">Those that aren't in the answers and that nobody has judged yet. Until then they count as loose.</param>
internal sealed record Outcome(Line Line, LinePicks Picks, bool Passed, string Why, bool CalledRelated, int Shown, string[] Loose, string[] Open);

/// <summary>The answers: which skills, sentences and roles are right for a line.</summary>
internal sealed class Answers(Suite suite, TrialRecord record, Dictionary<(string Line, string Pick), bool> judged)
{
    /// <summary>Whether a skill has to do with what the line asks for. Null when only a reader can tell.</summary>
    public bool? Fits(Line line, string skill) =>
        line.Skills.Contains(skill) || line.AlsoRelated.Contains(skill) || line.AlsoFine.Contains(skill) ? true
        : judged.TryGetValue((line.Text, skill), out var fits) ? fits : null;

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
        var sentences = rows.Where(r => r.Sentence is not null).Select(r => r.Sentence!).ToArray();
        var wrong = sentences.Any(s => Fits(line, s) != true);

        // Everything the line shows, whether or not it decides if the line passes.
        var shown = skills.Select(s => (Pick: s, Fits: Fits(line, s)))
            .Concat(sentences.Select(s => (Pick: s.Text, Fits: Fits(line, s))))
            .Concat(picks.Role is { } role ? [(Pick: role, Fits: line.Roles.Contains(role))] : []).ToArray();
        var none = line.Kind == "nothing";

        Outcome Result(bool passed, string why, bool calledRelated = false) => new(line, picks, passed, why, calledRelated, shown.Length,
            shown.Where(s => none || s.Fits != true).Select(s => s.Pick).ToArray(), none ? [] : shown.Where(s => s.Fits is null).Select(s => s.Pick).ToArray());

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
