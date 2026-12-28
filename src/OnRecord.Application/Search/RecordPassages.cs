using System.Text.RegularExpressions;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Search;

/// <summary>A short piece of the record to search, and what it came from.</summary>
internal sealed record RecordPassage(SearchHint Source, string Text);

/// <summary>
/// Splits the record into passages: one for each skill, role, project summary, and story paragraph or bullet. One that is
/// too long for the embedder becomes several that overlap, so none of it is ignored.
/// </summary>
internal static partial class RecordPassages
{
    private const int OverlapTokens = 20;

    public static IReadOnlyList<RecordPassage> Split(KnowledgeBase knowledge, Func<string, int> countTokens, int maxTokens)
    {
        var passages = new List<RecordPassage>();

        void Add(SearchHintKind kind, string id, string prefix, string text) =>
            passages.AddRange(Fit(prefix, text, countTokens, maxTokens).Select(t => new RecordPassage(new SearchHint(kind, id), t)));

        foreach (var skill in knowledge.Skills)
        {
            Add(SearchHintKind.Skill, skill.Name, "", $"{skill.Category}: {string.Join(", ", skill.Names)}. {skill.Note}");
        }

        foreach (var role in knowledge.Roles)
        {
            Add(SearchHintKind.Role, role.Id, "", $"{role.Title}, {role.Employer}. {role.Summary}");
        }

        foreach (var project in knowledge.Projects)
        {
            // Every passage starts with the project's title, so a detail is still tied to the work it belongs to.
            var prefix = $"{project.Title}. ";
            Add(SearchHintKind.Project, project.Id, prefix, project.Summary);
            foreach (var part in Break().Split(Heading().Replace(project.Story.ReplaceLineEndings("\n"), "\n")))
            {
                Add(SearchHintKind.Project, project.Id, prefix, part);
            }
        }

        return passages;
    }

    private static IEnumerable<string> Fit(string prefix, string text, Func<string, int> countTokens, int maxTokens)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var start = 0;
        while (start < words.Length)
        {
            var end = start + 1;
            while (end < words.Length && countTokens(prefix + string.Join(' ', words[start..(end + 1)])) <= maxTokens)
            {
                end++;
            }

            yield return prefix + string.Join(' ', words[start..end]);
            if (end == words.Length)
            {
                yield break;
            }

            // Step back over the last few words, but always move on by at least one.
            var next = end;
            for (var overlap = 0; next > start + 1 && overlap < OverlapTokens;)
            {
                overlap += Math.Max(1, countTokens(words[--next]));
            }

            start = next;
        }
    }

    /// <summary>A Markdown heading line. Headings such as "How" say nothing about the work.</summary>
    [GeneratedRegex(@"^#{1,6}[ \t].*$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    /// <summary>A blank line, or the marker of a list item.</summary>
    [GeneratedRegex(@"(?:^|\n)[ \t]*(?:\n[ \t]*)*(?:(?:[-*+]|\d+\.)[ \t]+)|\n[ \t]*\n")]
    private static partial Regex Break();
}
