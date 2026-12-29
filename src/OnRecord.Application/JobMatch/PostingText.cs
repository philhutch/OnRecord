using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnRecord.Application.JobMatch;

/// <summary>One line of a posting, without its bullet and other marks.</summary>
internal sealed record PostingLine(string Text)
{
    /// <summary>
    /// The text for looking up phrases: lower case, short forms written out ("you'll" is "you will"), and one space
    /// around every word.
    /// </summary>
    public string Words { get; } = PostingText.WordsOf(Text);

    /// <summary>The bullet's sign, or null for a line without one. A list inside another one often has its own.</summary>
    public string? Bullet { get; init; }

    /// <summary>The white space before the line.</summary>
    public int Indent { get; init; }

    /// <summary>The line's length in the posting, with its marks.</summary>
    public int Length { get; init; }

    public bool AfterBlank { get; init; }

    /// <summary>A heading in Markdown, or a line that is bold from start to end.</summary>
    public bool IsMarked { get; init; }

    /// <summary>One of several sentences on a line.</summary>
    public bool IsPartOfParagraph { get; init; }

    /// <summary>A heading that also says something itself: "Requirements: 5+ years of C#".</summary>
    public bool IsHeadingToo { get; init; }

    public bool IsBullet => Bullet is not null;

    public int WordCount => Words.Count(c => c == ' ') - 1;

    public bool EndsSentence => PostingText.EndsSentence(Text);

    /// <summary>It ends as a line above a list does: "You have:", "You have...".</summary>
    public bool LeadsIn => Text[^1] is ':' or '…' || Text.EndsWith("...", StringComparison.Ordinal);

    public bool Has(IEnumerable<string> phrases) => PostingText.Has(Words, phrases);

    public bool StartsWith(IEnumerable<string> phrases) => phrases.Any(p => Words.StartsWith($" {p} ", StringComparison.Ordinal));

    /// <summary>A bullet in the list inside <paramref name="parent"/>.</summary>
    public bool IsUnder(PostingLine parent) => IsBullet && parent.IsBullet && (Indent > parent.Indent || Bullet != parent.Bullet);
}

/// <summary>
/// Takes a pasted posting apart into lines and sentences. It finds the bullets, whatever sign stands for them, takes off
/// Markdown marks, and puts lines back together that were cut at a fixed width, as in a PDF or an email.
/// </summary>
internal static partial class PostingText
{
    /// <summary>The widest line in a text that was cut at a fixed width. Text copied from a page has longer ones.</summary>
    private const int WidestCutText = 110;

    private const int NarrowestCutText = 40;

    private const int MaxItemWords = 6;

    /// <summary>Looks like a space, and some job boards put it behind a bullet, but .NET doesn't count it as white space.</summary>
    private const char EmptyBraille = '\u2800';

    public static List<PostingLine> Lines(string posting)
    {
        var raw = Invisible().Replace(posting, "").Replace(EmptyBraille, ' ').Replace('\v', '\n').ReplaceLineEndings("\n").Split('\n');
        var emoji = EmojiBullets(raw);

        var lines = new List<PostingLine>();
        var isBlankAbove = false;
        string? bulletAbove = null;
        foreach (var item in raw)
        {
            var (text, bullet, isMarked) = WithoutMarks(item.Trim(), emoji);
            if (text.Length == 0)
            {
                // Some PDFs leave the bullet on a line of its own, above its text.
                isBlankAbove |= string.IsNullOrWhiteSpace(item);
                bulletAbove = bullet ?? bulletAbove;
                continue;
            }

            foreach (var part in AtInlineBullets(new PostingLine(text) { Bullet = bullet ?? bulletAbove }))
            {
                lines.Add(part with
                {
                    IsMarked = isMarked,
                    AfterBlank = isBlankAbove,
                    Indent = item.Length - item.TrimStart().Length,
                    Length = item.TrimEnd().Length,
                });
                (isBlankAbove, bulletAbove) = (false, null);
            }
        }

        return [.. JoinCutLines(lines).SelectMany(SentencesOf)];
    }

    public static bool EndsSentence(string text) =>
        SentenceStop().IsMatch(text) && !text.EndsWith("...", StringComparison.Ordinal) && !ShortForm().IsMatch(text);

    /// <summary>Whether one of the phrases is in a text, as whole words.</summary>
    /// <param name="words">The text as in <see cref="WordsOf"/>.</param>
    public static bool Has(string words, IEnumerable<string> phrases) => phrases.Any(p => words.Contains($" {p} ", StringComparison.Ordinal));

    /// <summary>
    /// The parts of a list on one line, or none when it isn't one: "nobody has all of this, so please apply even if you only have some".
    /// Amounts and brackets stay whole: "C#, message queues (Kafka, RabbitMQ), and budgets over $250,000".
    /// </summary>
    public static List<string> Items(string text)
    {
        var items = Item().Matches(EtCetera().Replace(text, "")).Select(m => LeadingAnd().Replace(m.Value.Trim(), ""))
            .Where(i => i.Any(char.IsLetterOrDigit))
            .ToList();
        return items.TrueForAll(i => i.Split(' ').Length <= MaxItemWords && !EndsSentence(i)) ? items : [];
    }

    /// <summary>The text in lower case with one space around every word, and nothing else but the signs in "C#", "5+" and "$90".</summary>
    public static string WordsOf(string text)
    {
        var plain = Contraction().Replace(text.ToLowerInvariant().Replace('\u2019', '\'').Replace('\u2018', '\''), m => m.Value switch
        {
            "&" => " and ",
            "'ll" => " will",
            "'re" => " are",
            "'ve" => " have",
            "'d" => " would",
            "n't" => " not",
            _ => " is",
        });

        var words = new StringBuilder(" ");
        foreach (var c in plain.Where(c => c != '\''))
        {
            if (char.IsLetterOrDigit(c) || c is '+' or '#' or '$' or '€' or '£')
            {
                words.Append(c);
            }
            else if (words[^1] != ' ')
            {
                words.Append(' ');
            }
        }

        return words[^1] == ' ' ? words.ToString() : words.Append(' ').ToString();
    }

    /// <summary>
    /// The emoji that stand for bullets: those that start several lines. One that starts a single line, or the headings,
    /// is only there for looks.
    /// </summary>
    private static HashSet<string> EmojiBullets(IEnumerable<string> lines) =>
        lines.Select(l => l.TrimStart())
            .Select(l => (Emoji: LeadingEmoji(l), Line: l))
            .Where(l => l.Emoji is not null)
            .GroupBy(l => l.Emoji!, l => l.Line, StringComparer.Ordinal)
            .Where(g => g.Count() > 1 && !g.Any(l => PostingHeading.KindOf(WordsOf(l)) is not null))
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

    private static string? LeadingEmoji(string line)
    {
        if (line.Length == 0)
        {
            return null;
        }

        var first = StringInfo.GetNextTextElement(line);
        return CharUnicodeInfo.GetUnicodeCategory(line, 0) == UnicodeCategory.OtherSymbol || first.Contains('\u20E3') ? first : null;
    }

    private static (string Text, string? Bullet, bool IsMarked) WithoutMarks(string line, HashSet<string> emoji)
    {
        var heading = MarkdownHeading().Match(line);
        var text = line[heading.Length..];
        var isMarked = heading.Success || WholeLineEmphasis().IsMatch(text);
        text = MarkdownLink().Replace(Emphasis().Replace(Bold().Replace(text, "$2"), "$2"), "$1");

        var sign = BulletSign().Match(text);
        string? bullet = null;
        if (sign.Success)
        {
            // Every number or letter of a list is the same sign.
            bullet = char.IsAsciiDigit(sign.Value.TrimStart('(')[0]) ? "1" : sign.Value.Contains(')') ? "a" : sign.Value.Trim();
            text = text[sign.Length..];
        }

        while (LeadingEmoji(text) is { } symbol)
        {
            bullet ??= emoji.Contains(symbol) ? symbol : null;
            text = text[symbol.Length..].TrimStart();
        }

        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Any(char.IsLetterOrDigit) ? (text, bullet, isMarked && bullet is null) : ("", text.Length == 0 ? bullet : null, false);
    }

    /// <summary>
    /// "Skills: • C# • Kafka" is a list on one line. In "Seattle • Hybrid", which doesn't start one, the sign only keeps
    /// the words apart.
    /// </summary>
    private static IEnumerable<PostingLine> AtInlineBullets(PostingLine line)
    {
        var parts = InlineBullet().Split(line.Text);
        return parts.Length > 1 && (line.IsBullet || parts[0].EndsWith(':'))
            ? parts.Where(p => p.Any(char.IsLetterOrDigit)).Select((part, i) => new PostingLine(part) { Bullet = line.Bullet ?? (i > 0 ? "•" : null) })
            : [line];
    }

    /// <summary>Joins a line to the one above when that was cut because the next word didn't fit, so both stay one requirement.</summary>
    private static List<PostingLine> JoinCutLines(List<PostingLine> lines)
    {
        var width = lines.Count == 0 ? 0 : lines.Max(l => l.Length);
        if (width > WidestCutText)
        {
            return lines;
        }

        // Two sentences that go on in lower case show that the text was cut. Only then can a line that starts with a capital
        // belong to the one above.
        var isCut = lines.Zip(lines.Skip(1)).Count(pair => GoesOn(pair.First, pair.Second, width, isCut: null)) >= 2;
        var joined = new List<PostingLine>();
        foreach (var line in lines)
        {
            if (joined.Count > 0 && GoesOn(joined[^1], line, width, isCut))
            {
                var above = joined[^1];
                joined[^1] = new PostingLine($"{above.Text} {line.Text}")
                {
                    Bullet = above.Bullet,
                    AfterBlank = above.AfterBlank,
                    Indent = above.Indent,
                    Length = line.Length,
                };
            }
            else
            {
                joined.Add(line);
            }
        }

        return joined;
    }

    /// <param name="isCut">Whether other lines of the text were cut, or null while that is still the question.</param>
    private static bool GoesOn(PostingLine above, PostingLine line, int width, bool? isCut)
    {
        if (line.IsBullet || line.AfterBlank || line.IsMarked || above.IsMarked)
        {
            return false;
        }

        if (above.IsBullet && line.Indent > above.Indent)
        {
            return true;
        }

        if (width < NarrowestCutText || above.EndsSentence || above.Text[^1] is ':' or ';')
        {
            return false;
        }

        // "Software that people depend on" can be a whole line, so one of those shows nothing by itself.
        var goesOn = char.IsLower(line.Text[0]) || line.Text[0] == '(' || OpenEnd().IsMatch(above.Text)
            || (isCut is not false && Preposition().IsMatch(above.Text));
        var neededWidth = above.Length + 1 + line.Text.Split(' ', 2)[0].Length;
        return neededWidth > width * (goesOn ? 0.8 : 0.9) && (goesOn || isCut is true);
    }

    /// <summary>A paragraph's sentences, each as a line. A bullet stays whole.</summary>
    private static IEnumerable<PostingLine> SentencesOf(PostingLine line)
    {
        var sentences = line.IsBullet ? [line.Text] : Sentences(line.Text).ToList();
        return sentences.Count == 1
            ? [line]
            : sentences.Select((s, i) => new PostingLine(s) { AfterBlank = line.AfterBlank && i == 0, IsPartOfParagraph = true });
    }

    /// <summary>A full stop inside a name (.NET, Node.js) or in a short form (e.g.) ends nothing.</summary>
    public static IEnumerable<string> Sentences(string paragraph)
    {
        var start = 0;
        foreach (Match gap in SentenceGap().Matches(paragraph))
        {
            var sentence = paragraph[start..(gap.Index + gap.Length)].Trim();
            if (!ShortForm().IsMatch(sentence))
            {
                yield return sentence;
                start = gap.Index + gap.Length;
            }
        }

        yield return paragraph[start..];
    }

    /// <summary>Zero-width characters and soft hyphens, which would split a word such as C# in two.</summary>
    [GeneratedRegex(@"[\u00AD\u200B\u2060\uFEFF]")]
    private static partial Regex Invisible();

    // A sign that is always a bullet, or a dash, star, number or letter that is one at the start of a line. Word leaves
    // some of its bullets as a letter and a tab.
    [GeneratedRegex(@"^(?:[•●○◦∙·▪▫■□◆◇►▶▸▹➤➢➔→⇒»✓✔☑❖‣⁃\uF0A7\uF0B7]\uFE0F?|[-–—*](?![-–—*])|\+(?=\s|$)|[oqvØü§](?=\t)|o(?=\s|$)|\(?\d{1,2}[.)](?=\s|$)|[a-z]\)(?=\s|$))\s*")]
    private static partial Regex BulletSign();

    [GeneratedRegex(@"\s*[•●▪■◦‣]\s*")]
    private static partial Regex InlineBullet();

    [GeneratedRegex(@"(?:\([^()]*\)|(?<=\d),(?=\d)|[^,;|•·])+")]
    private static partial Regex Item();

    [GeneratedRegex(@"^(?:and|or)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadingAnd();

    /// <summary>The end of "C#, Kafka, etc." and "C#, Kafka and more".</summary>
    [GeneratedRegex(@"[\s,;]+(?:(?:and|or|&)\s+)?(?:etc|more|others|so on)\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EtCetera();

    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex MarkdownHeading();

    [GeneratedRegex(@"^(\*{1,3}|_{1,3})(?=\S)[^*_]+\1\W*$")]
    private static partial Regex WholeLineEmphasis();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)\1")]
    private static partial Regex Bold();

    /// <summary>A word or line between single stars or underscores. A star with a space behind it is a bullet.</summary>
    [GeneratedRegex(@"(?<![\w*])([*_])(?=[^\s*_])([^*_]+)(?<=\S)\1(?![\w*])")]
    private static partial Regex Emphasis();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)\s]+\)")]
    private static partial Regex MarkdownLink();

    /// <summary>The end of a sentence and the space after it. The next one starts with a capital, a number, a quote or .NET.</summary>
    [GeneratedRegex(@"[.!?]+[)""'\u2019\u201D]*\s+(?=[\p{Lu}\p{Nd}""'(.\u2018\u201C])")]
    private static partial Regex SentenceGap();

    [GeneratedRegex(@"[.!?][)""'\u2019\u201D]*$")]
    private static partial Regex SentenceStop();

    // "e.g.", "B.Sc." and "U.S." have a single letter between their full stops, which "ASP.NET." doesn't.
    [GeneratedRegex(@"(?:^|[\s(])(?:\p{L}\.\p{L}{1,3}|\p{L}{2}\.\p{L}|vs|incl|approx|min|max|sr|jr|dr|mr|mrs|ms|st)\.$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShortForm();

    /// <summary>A line that can't end where it does, because the sentence goes on.</summary>
    [GeneratedRegex(@"(?:[,&/(]|\b(?:and|or|the|a|an))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenEnd();

    [GeneratedRegex(@"\b(?:as|by|for|in|of|on|to|with)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Preposition();

    [GeneratedRegex(@"&|'ll\b|'re\b|'ve\b|'d\b|n't\b|(?<=\b(?:what|who|here|it|that|there))'s\b")]
    private static partial Regex Contraction();
}
