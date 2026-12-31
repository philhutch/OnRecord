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
    /// Words that commonly follow a skill name at the start of a posting requirement ("React experience",
    /// "React developer", "React is a plus", "React or Vue") rather than starting an ordinary prose sentence.
    /// </summary>
    private static readonly HashSet<string> FollowingSkillWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "or",
        "experience", "developer", "developers", "development", "engineer", "engineers", "engineering",
        "skill", "skills", "knowledge", "expertise", "proficiency", "background", "familiarity",
        "required", "preferred", "essential", "mandatory", "recommended",
        "is", "with", "in",
        "apps", "applications", "components", "frontend", "framework", "library", "stack", "projects",
    };

    /// <summary>
    /// A single word whose casing could come from ordinary sentence-start capitalization (such as "React", "Go",
    /// "Authorization"), as opposed to acronyms ("REST") or mixed-case names ("TypeScript", "React.js").
    /// </summary>
    private static bool IsSentenceCaseWord(string term) =>
        term.Length >= 2 && char.IsUpper(term[0]) && term.Skip(1).All(char.IsLower);

    private static bool IsAtSentenceStart(string text, int index)
    {
        if (IsAtLineStart(text, index))
        {
            return true;
        }

        var pos = index - 1;
        while (pos >= 0 && text[pos] is ' ' or '\t' or '"' or '\'' or '\u201C' or '\u2018' or '(' or '[' or '*' or '_' or '`')
        {
            pos--;
        }

        return pos < 0 || text[pos] is '\n' or '\r' or '.' or '!' or '?' or ':';
    }

    /// <summary>
    /// Whether nothing before <paramref name="index"/> on the current line is a word: only whitespace, bullets
    /// or symbols ("●", "▪", "✓", ">"), Markdown formatting ("**"), or an optional numbered list prefix ("1.", "1)").
    /// </summary>
    private static bool IsAtLineStart(string text, int index)
    {
        var lineStart = index == 0 ? 0 : text.LastIndexOfAny(['\n', '\r'], index - 1) + 1;
        var pos = lineStart;
        while (pos < index && text[pos] is ' ' or '\t')
        {
            pos++;
        }

        var digitStart = pos;
        while (pos < index && char.IsDigit(text[pos]))
        {
            pos++;
        }

        if (pos > digitStart && pos < index && text[pos] is '.' or ')')
        {
            pos++;
        }
        else
        {
            pos = digitStart;
        }

        while (pos < index)
        {
            if (char.IsLetterOrDigit(text[pos]))
            {
                return false;
            }

            pos++;
        }

        return true;
    }

    private static bool FollowedByNameContext(string text, int end)
    {
        // Closing quote directly after the single word ("React" framework).
        if (end < text.Length && text[end] is '"' or '\'' or '\u201D' or '\u2019')
        {
            return true;
        }

        // Skip closing inline formatting ("**React**", "`React` experience") attached directly to the word.
        var afterTerm = end;
        while (afterTerm < text.Length && text[afterTerm] is '*' or '_' or '`')
        {
            afterTerm++;
        }

        var next = afterTerm;
        while (next < text.Length && text[next] is ' ' or '\t')
        {
            next++;
        }

        var hadSpace = next > afterTerm;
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

        // Conjunction or posting word ("React or Vue", "React experience", "React developer", "React is a plus").
        if (!hadSpace)
        {
            return false;
        }

        var wordEnd = next;
        while (wordEnd < text.Length && char.IsLetterOrDigit(text[wordEnd]))
        {
            wordEnd++;
        }

        return wordEnd > next && FollowingSkillWords.Contains(text[next..wordEnd]);
    }
}
