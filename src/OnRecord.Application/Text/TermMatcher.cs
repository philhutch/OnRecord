namespace OnRecord.Application.Text;

/// <summary>
/// Whole-term matching for technology names such as "C#", "C++", ".NET" and "Node.js",
/// where regular-expression word boundaries don't work.
/// </summary>
/// <remarks>
/// A term must not run on into a neighbouring word. Letters and digits run on, and so do
/// <c>#</c> and <c>+</c> after a term ("C" is not in "C#" or "C++"). A dot runs on when it joins
/// two words ("js" is not in "Node.js"), but not at the end of a sentence. A term that starts
/// with a dot can follow a word (".NET" is in "ASP.NET"), and a term that ends in a symbol can be
/// followed by a version number ("C#" is in "C#12").
/// </remarks>
public static class TermMatcher
{
    public static bool ContainsTerm(string text, string term, bool matchCase = false) =>
        IndexesOfTerm(text, term, matchCase).Any();

    /// <summary>
    /// Every position where <paramref name="term"/> appears as a whole term. When <paramref name="matchCase"/> is
    /// true, letter casing must match (<see cref="StringComparison.Ordinal"/>).
    /// </summary>
    public static IEnumerable<int> IndexesOfTerm(string text, string term, bool matchCase = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(term))
        {
            yield break;
        }

        term = term.Trim();
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var index = text.IndexOf(term, comparison);
        while (index >= 0)
        {
            var end = index + term.Length;
            if (StartsCleanly(text, index, term) && EndsCleanly(text, end, term))
            {
                yield return index;
            }

            index = text.IndexOf(term, index + 1, comparison);
        }
    }

    private static bool StartsCleanly(string text, int index, string term)
    {
        if (index == 0 || term[0] == '.')
        {
            return true;
        }

        var before = text[index - 1];
        if (char.IsLetterOrDigit(before))
        {
            return false;
        }

        // "Node.js": the dot joins "js" to the word before it.
        return !(before == '.' && index >= 2 && char.IsLetterOrDigit(text[index - 2]));
    }

    private static bool EndsCleanly(string text, int end, string term)
    {
        if (end == text.Length || !char.IsLetterOrDigit(term[^1]))
        {
            return true;
        }

        var after = text[end];
        if (char.IsLetterOrDigit(after) || after is '#' or '+')
        {
            return false;
        }

        // "ASP.NET": the dot joins the next word on. A dot followed by a space or the end is punctuation.
        return !(after == '.' && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]));
    }
}
