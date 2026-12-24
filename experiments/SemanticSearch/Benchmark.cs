using OnRecord.Application.Ports;
using OnRecord.Application.Queries;

namespace SemanticSearch;

internal sealed record Case(string Split, string Kind, string[] Expected, string Text)
{
    public static Case Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length != 4 || parts[0] is not ("dev" or "test") ||
            parts[1] is not ("exact" or "related" or "closest" or "none") ||
            (parts[1] == "none") != (parts[2] == "") || string.IsNullOrWhiteSpace(parts[3]))
        {
            throw new InvalidDataException(line);
        }
        return new(parts[0], parts[1], parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries), parts[3]);
    }
}

internal sealed record Retrieval(RequirementMatch Direct, SemanticHit[] Candidates);

internal sealed class Retriever(RecordQueries queries, ISemanticSearch? index)
{
    public Retrieval Find(string text)
    {
        var direct = queries.MatchRequirements([text]).Requirements.Single();
        if (index is null)
        {
            return new(direct, []);
        }
        var names = direct.Skills.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var hits = index.Search(text, names.Count + 3)
            .Where(h => h.Kind != SemanticSourceKind.Skill || !names.Contains(h.Id))
            .Take(3).ToArray();
        return new(direct, hits);
    }
}

internal sealed record Trial(Case Case, Retrieval Result)
{
    public bool DirectHit => Result.Direct.Skills.Any(s => Case.Expected.Contains(s.Name));
    public bool Found(float cutoff, int limit = 3) => DirectHit ||
        Result.Candidates.Take(limit).Any(h => h.Score >= cutoff && Case.Expected.Contains(h.Id));
    public bool Suggested(float cutoff) => Result.Candidates.Any(h => h.Score >= cutoff);
    public int Extra(float cutoff) => Result.Candidates.Count(h => h.Score >= cutoff && !Case.Expected.Contains(h.Id));
}

// Two exploratory cutoffs. Neither the labels nor the scores are sent to a visitor.
internal sealed record Thresholds(float Show, float Related)
{
    public static Thresholds Fit(IEnumerable<Trial> trials)
    {
        var dev = trials.Where(t => t.Case.Split == "dev" && t.Case.Kind != "exact").ToArray();
        var none = dev.Where(t => t.Case.Kind == "none").ToArray();
        var near = dev.Where(t => t.Case.Kind == "closest").ToArray();
        var related = dev.Where(t => t.Case.Kind == "related").ToArray();

        // Maximize source recovery subject to the design's false-positive ceiling.
        // Break ties by returning fewer unlabelled candidates, then the higher threshold.
        var grid = Enumerable.Range(0, 102).Select(i => i / 100f).ToArray();
        var show = grid.Where(c => none.Count(t => t.Suggested(c)) * 5 <= none.Length)
            .OrderByDescending(c => dev.Count(t => t.Found(c)))
            .ThenBy(c => dev.Sum(t => t.Extra(c)))
            .ThenByDescending(c => c).First();
        var strong = grid.Where(c => c >= show && !none.Any(t => t.Suggested(c)) &&
                near.Count(t => t.Suggested(c)) * 10 <= near.Length)
            .OrderByDescending(c => related.Count(t => t.Found(c)))
            .ThenByDescending(c => c).First();
        return new(show, strong);
    }
}
