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
            var prefix = Prefix(project.Title, countTokens, maxTokens);
            Add(SearchHintKind.Project, project.Id, prefix, project.Summary);
            foreach (var part in Break().Split(Heading().Replace(project.Story.ReplaceLineEndings("\n"), "\n")))
            {
                Add(SearchHintKind.Project, project.Id, prefix, part);
            }
        }

        return passages;
    }

    /// <summary>
    /// As much of the title as takes up at most a quarter of a passage, so a long one can't crowd out the text itself. Nothing
    /// when not even its first word fits.
    /// </summary>
    private static string Prefix(string title, Func<string, int> countTokens, int maxTokens)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var count = words.Length; count > 0; count--)
        {
            var prefix = string.Join(' ', words[..count]) + ". ";
            if (countTokens(prefix.TrimEnd()) <= maxTokens / 4)
            {
                return prefix;
            }
        }

        return "";
    }

    /// <summary>
    /// The words of a text. One that doesn't fit in a passage, such as a long web address or a sentence in a language
    /// written without spaces, is cut into pieces that do.
    /// </summary>
    private static IEnumerable<string> Words(string prefix, string text, Func<string, int> countTokens, int maxTokens)
    {
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            for (var start = 0; start < word.Length;)
            {
                var length = word.Length - start;
                while (length > 1 && countTokens(prefix + word.Substring(start, length)) > maxTokens)
                {
                    length /= 2;
                }

                // Don't cut a character that takes two chars, such as an emoji, in half.
                if (start + length < word.Length && char.IsSurrogatePair(word, start + length - 1))
                {
                    length += length > 1 ? -1 : 1;
                }

                yield return word.Substring(start, length);
                start += length;
            }
        }
    }

    private static IEnumerable<string> Fit(string prefix, string text, Func<string, int> countTokens, int maxTokens)
    {
        var words = Words(prefix, text, countTokens, maxTokens).ToArray();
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
