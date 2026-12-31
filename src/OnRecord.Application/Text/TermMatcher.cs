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
    /// true, letter casing must match, and a sentence-case word (such as "React") at the start of a sentence is
    /// skipped when the following word shows ordinary prose ("React quickly...", "Authorization to work...").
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
                && (!sentenceCaseWord || !IsAtSentenceStart(text, index) || !FollowedByProse(text, end)))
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
    /// Words directly after a sentence-start word that show ordinary prose ("Authorization to work", "Go the extra mile",
    /// "Go above and beyond", "Go out of your way", "Authorization for...") rather than a skill requirement.
    /// </summary>
    private static readonly HashSet<string> ProseFollowingWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "to", "the", "above", "beyond", "out", "for",
    };

    /// <summary>
    /// Requirement qualifiers that follow an "-ly" adverb after a skill name ("React strongly preferred",
    /// "React strictly required", "React highly recommended", "React strongly desired").
    /// </summary>
    private static readonly HashSet<string> RequirementQualifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "preferred", "required", "recommended", "desired",
    };

    /// <summary>
    /// Words ending in "-ly" that aren't manner adverbs after a verb ("React only", "React family of libraries").
    /// </summary>
    private static readonly HashSet<string> NonAdverbLyWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "only", "family",
    };

    private static bool IsHorizontalWhitespace(char c) => char.IsWhiteSpace(c) && c is not ('\r' or '\n');

    private static bool IsInlineFormatting(char c) => c is '*' or '_' or '`';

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
        while (pos >= 0 && (IsHorizontalWhitespace(text[pos]) || IsInlineFormatting(text[pos]) || text[pos] is '"' or '\'' or '\u201C' or '\u2018' or '(' or '['))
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
        while (pos < index && IsHorizontalWhitespace(text[pos]))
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

    private static bool FollowedByProse(string text, int end)
    {
        // Skip closing inline formatting ("**React** quickly") attached directly to the word.
        var afterTerm = end;
        while (afterTerm < text.Length && IsInlineFormatting(text[afterTerm]))
        {
            afterTerm++;
        }

        var next = afterTerm;
        while (next < text.Length && IsHorizontalWhitespace(text[next]))
        {
            next++;
        }

        var hadSpace = next > afterTerm;
        if (next == text.Length || text[next] is '\r' or '\n')
        {
            return false;
        }

        // Hyphenated compound ("Go-to-market"): inspect the word right after the hyphen.
        if (!hadSpace)
        {
            if (text[next] == '-' && next + 1 < text.Length && char.IsLetter(text[next + 1]))
            {
                next++;
            }
            else
            {
                return false;
            }
        }
        else
        {
            // Skip opening inline formatting ("React **quickly** when something breaks").
            while (next < text.Length && IsInlineFormatting(text[next]))
            {
                next++;
            }
        }

        if (next == text.Length || !char.IsLetter(text[next]))
        {
            return false;
        }

        var wordEnd = next;
        while (wordEnd < text.Length && char.IsLetterOrDigit(text[wordEnd]))
        {
            wordEnd++;
        }

        var word = text[next..wordEnd];
        if (ProseFollowingWords.Contains(word))
        {
            return true;
        }

        if (word.Length >= 4
            && word.EndsWith("ly", StringComparison.OrdinalIgnoreCase)
            && !NonAdverbLyWords.Contains(word))
        {
            var afterAdverb = wordEnd;
            while (afterAdverb < text.Length && (IsHorizontalWhitespace(text[afterAdverb]) || IsInlineFormatting(text[afterAdverb])))
            {
                afterAdverb++;
            }

            var qualifierEnd = afterAdverb;
            while (qualifierEnd < text.Length && char.IsLetterOrDigit(text[qualifierEnd]))
            {
                qualifierEnd++;
            }

            return qualifierEnd == afterAdverb || !RequirementQualifiers.Contains(text[afterAdverb..qualifierEnd]);
        }

        return false;
    }
}
