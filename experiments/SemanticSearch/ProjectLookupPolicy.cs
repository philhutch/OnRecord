using OnRecord.Application.Chat;
using System.Text.Json;

namespace SemanticSearch;

/// <summary>Per-question policy for the retrieval experiment. The caller supplies canonical IDs.</summary>
internal sealed class ProjectLookupPolicy(IEnumerable<string>? allowedProjectIds)
{
    // A null scope permits all projects. An empty scope permits none.
    private readonly HashSet<string>? _allowed = allowedProjectIds?.ToHashSet(StringComparer.Ordinal);

    internal bool Allows(string id) => _allowed is null || _allowed.Contains(id);

    internal string[] Leads(IEnumerable<string> ranked, int limit) =>
        ranked.Where(Allows).Distinct(StringComparer.Ordinal).Take(limit).ToArray();

    // A scoped replay exposes only the question check and exact project IDs.
    // Other record tools can return projects indirectly.
    internal bool AllowsTool(ToolCallContent call)
    {
        if (_allowed is null || call.Name == "check_question")
            return true;
        if (call.Name != "get_project" || call.Arguments.ValueKind != JsonValueKind.Object)
            return false;
        var fields = call.Arguments.EnumerateObject().ToArray();
        return fields.Length == 1 && fields[0].NameEquals("idOrTitle")
            && fields[0].Value.ValueKind == JsonValueKind.String
            && Allows(fields[0].Value.GetString()!);
    }

    // Use the whole request for both passage selection and scoring.
    internal static Dictionary<string, float> Score(
        string question, IReadOnlyDictionary<string, string> passages,
        Func<string, float[]> encodeQuestion, Func<string, float[]> encodePassage)
    {
        var query = encodeQuestion(question);
        return passages.ToDictionary(pair => pair.Key, pair =>
        {
            var vector = encodePassage(pair.Value);
            if (vector.Length != query.Length || vector.Length == 0)
                throw new ArgumentException("Expected nonempty embeddings of the same dimension.");
            return query.Zip(vector, (a, b) => a * b).Sum();
        }, StringComparer.Ordinal);
    }

    // The caller supplies untried leads after deciding that evidence is insufficient.
    internal string? Automatic(IEnumerable<string> untried, IReadOnlyDictionary<string, float> scores,
        int remainingLookups)
    {
        if (remainingLookups < 2)
            return null;
        return untried.Where(id => Allows(id) && scores.TryGetValue(id, out var s) && float.IsFinite(s))
            .MaxBy(id => scores[id]);
    }
}
