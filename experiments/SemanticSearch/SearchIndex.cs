using System.Text.RegularExpressions;
using OnRecord.Application.Ports;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Infrastructure.SemanticSearch;

internal sealed record Source(SemanticSourceKind Kind, string Id, string Excerpt)
{
    // Resolve by kind and id. The benchmark labels refer to this snapshot's unique short names.
    public static IEnumerable<Source> Read(KnowledgeBase record)
    {
        foreach (var skill in record.Skills)
        {
            yield return new(SemanticSourceKind.Skill, skill.Name, $"{skill.Category}: {string.Join(", ", skill.Names)}. {skill.Note}".Trim());
        }
        foreach (var role in record.Roles)
        {
            yield return new(SemanticSourceKind.Role, role.Id, $"{role.Title}, {role.Employer}. {role.Summary}");
        }
        foreach (var project in record.Projects)
        {
            yield return new(SemanticSourceKind.Project, project.Id, $"{project.Title}. {project.Summary}");
            // Index each paragraph and bullet from the sample, including the narrative before the bullets.
            var body = project.Story.ReplaceLineEndings("\n");
            foreach (var item in body.Split(["\n\n", "\n- "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                         .Where(item => !item.StartsWith('#')))
            {
                yield return new(SemanticSourceKind.Project, project.Id, $"{project.Title}. {item.TrimStart('-', ' ')}");
            }
        }
    }
}

// Built once per model and knowledge snapshot. Keep only the best passage per source.
internal sealed class SearchIndex : ISemanticSearch
{
    private readonly Func<string, float[]> _query;
    private readonly (Source Source, float[] Vector)[] _index;

    private SearchIndex(IEnumerable<Source> sources, Func<string, float[]> document, Func<string, float[]> query)
    {
        _query = query;
        _index = sources.Select(s => (s, document(s.Excerpt))).ToArray();
    }

    public static SearchIndex Semantic(Source[] sources, OnnxEncoder encoder) =>
        new(sources, text => encoder.Encode(text, query: false), text => encoder.Encode(text, query: true));

    // Control for the benefit of searching more text, using binary term vectors over the very same passages.
    public static SearchIndex Lexical(Source[] sources)
    {
        static IEnumerable<string> Words(string text) =>
            Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).Distinct();

        var vocabulary = sources.SelectMany(s => Words(s.Excerpt)).Distinct().Index()
            .ToDictionary(pair => pair.Item, pair => pair.Index);

        float[] Encode(string text)
        {
            var words = Words(text).ToArray();
            var vector = new float[vocabulary.Count];
            foreach (var word in words)
            {
                if (vocabulary.TryGetValue(word, out int index))
                {
                    vector[index] = 1 / MathF.Sqrt(words.Length);
                }
            }
            return vector;
        }

        return new(sources, Encode, Encode);
    }

    public IReadOnlyList<SemanticHit> Search(string text, int limit)
    {
        var query = _query(text);
        return _index.Select(row => new SemanticHit(row.Source.Kind, row.Source.Id, Cosine(query, row.Vector)))
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Id, StringComparer.Ordinal)
            .DistinctBy(hit => (hit.Kind, hit.Id))
            .Take(limit).ToArray();
    }

    private static float Cosine(float[] left, float[] right)
    {
        // Both vectors are already normalized.
        float sum = 0;
        for (var i = 0; i < left.Length; i++)
        {
            sum += left[i] * right[i];
        }
        return sum;
    }
}
