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
    /// true, letter casing must match, and a sentence-case word (such as "React") at the start of a sentence counts
    /// only when what follows looks like a name or list rather than prose ("React or Vue", not "React quickly...").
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
        var sentenceCaseWord = matchCase && IsSentenceCaseWord(term);
        var index = text.IndexOf(term, comparison);
        while (index >= 0)
        {
            var end = index + term.Length;
            if (StartsCleanly(text, index, term)
                && EndsCleanly(text, end, term)
                && (!sentenceCaseWord || !IsAtSentenceStart(text, index) || FollowedByNameContext(text, end)))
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

    /// <summary>
    /// A single word whose casing could come from ordinary sentence-start capitalization (such as "React", "Go",
    /// "Authorization"), as opposed to acronyms ("REST") or mixed-case names ("TypeScript", "React.js").
    /// </summary>
    private static bool IsSentenceCaseWord(string term) =>
        term.Length >= 2 && char.IsUpper(term[0]) && term.Skip(1).All(char.IsLower);

    private static bool IsAtSentenceStart(string text, int index)
    {
        var pos = index - 1;
        while (pos >= 0 && text[pos] is ' ' or '\t' or '"' or '\'' or '\u201C' or '\u2018' or '(' or '[')
        {
            pos--;
        }

        if (pos < 0)
        {
            return true;
        }

        // A bullet marker at the start of a line ("- React quickly...", "• React quickly...").
        if (text[pos] is '-' or '\u2022' or '\u2013' or '\u2014' or '*')
        {
            var beforeBullet = pos - 1;
            while (beforeBullet >= 0 && text[beforeBullet] is ' ' or '\t')
            {
                beforeBullet--;
            }

            if (beforeBullet < 0 || text[beforeBullet] is '\n' or '\r')
            {
                return true;
            }
        }

        // A numbered list marker at the start of a line ("1) React quickly...").
        if (text[pos] == ')')
        {
            var beforeMarker = pos - 1;
            while (beforeMarker >= 0 && char.IsDigit(text[beforeMarker]))
            {
                beforeMarker--;
            }

            if (beforeMarker < pos - 1)
            {
                while (beforeMarker >= 0 && text[beforeMarker] is ' ' or '\t')
                {
                    beforeMarker--;
                }

                if (beforeMarker < 0 || text[beforeMarker] is '\n' or '\r')
                {
                    return true;
                }
            }
        }

        return text[pos] is '\n' or '\r' or '.' or '!' or '?' or ':';
    }

    private static bool FollowedByNameContext(string text, int end)
    {
        // Closing quote directly after the single word ("React" framework).
        if (end < text.Length && text[end] is '"' or '\'' or '\u201D' or '\u2019')
        {
            return true;
        }

        var next = end;
        while (next < text.Length && text[next] is ' ' or '\t')
        {
            next++;
        }

        var hadSpace = next > end;
        if (next == text.Length || text[next] is '\r' or '\n')
        {
            return true;
        }

        var ch = text[next];
        if (ch is ',' or '/' or ';' or ':' or '|' or '&' or '+' or '(' or ')' or '[' or ']' or '\u2014' or '\u2013')
        {
            return true;
        }

        // Spaced dash separator ("React - 3+ years"), not a hyphenated compound ("Go-to-market").
        if (hadSpace && ch == '-' && (next + 1 == text.Length || char.IsWhiteSpace(text[next + 1])))
        {
            return true;
        }

        // Sentence-ending punctuation at the end of the line ("React.").
        if (ch is '.' or '!' or '?' && (next + 1 == text.Length || text[next + 1] is '\r' or '\n'))
        {
            return true;
        }

        // Version number ("React 18", "Go 1.22").
        if (hadSpace && char.IsDigit(ch))
        {
            return true;
        }

        // Conjunction ("React or Vue", "React and TypeScript", "React and/or Vue").
        return hadSpace && (StartsWithWord(text, next, "and") || StartsWithWord(text, next, "or"));
    }

    private static bool StartsWithWord(string text, int index, string word)
    {
        if (index + word.Length > text.Length
            || !text.AsSpan(index, word.Length).Equals(word, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var after = index + word.Length;
        return after == text.Length || !char.IsLetterOrDigit(text[after]);
    }
}
