using System.Text;
using System.Text.RegularExpressions;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.JobMatch.Related;

/// <summary>
/// One sentence that describes a role, or a project under it, word for word. <see cref="Project"/> is null when it describes the role.
/// </summary>
internal sealed record RecordSentence(int Number, string Text, Role Role, Project? Project)
{
    /// <summary>The text for comparing words, as in <see cref="PostingText.WordsOf"/>.</summary>
    public string Words { get; } = PostingText.WordsOf(Text);
}

/// <summary>
/// Every sentence that describes the roles and projects on record, numbered: each role's summary, then the summary and story of each of
/// its projects. Headings, code and tables aren't sentences, and Markdown marks go. A list item is a sentence of its own.
/// </summary>
internal static partial class RecordSentences
{
    /// <summary>Stands for a piece of text that no Markdown rule may touch, such as a code span, until the others are done.</summary>
    private const char Held = '\uE000';

    /// <summary>In the list of what is around a text, a quote. A list item is a number of columns there.</summary>
    private const int Quote = 0;

    public static IReadOnlyList<RecordSentence> Of(KnowledgeBase knowledge)
    {
        var sentences = new List<RecordSentence>();

        void Add(Role role, Project? project, params string[] texts) =>
            sentences.AddRange(texts.SelectMany(In).Distinct(StringComparer.Ordinal)
                .Select((text, i) => new RecordSentence(sentences.Count + i + 1, text, role, project))
                .ToList());

        foreach (var role in knowledge.Roles)
        {
            Add(role, null, role.Summary);
            foreach (var project in knowledge.Projects.Where(p => p.RoleId == role.Id))
            {
                Add(role, project, project.Summary, project.Story);
            }
        }

        return sentences;
    }

    /// <summary>The sentences in a Markdown text, without its marks.</summary>
    internal static IEnumerable<string> In(string markdown) =>
        Blocks(Comment().Replace(markdown, ""))
            .Select(WithoutMarks)
            .SelectMany(SentencesOf)
            .Where(s => s.Any(char.IsLetterOrDigit));

    /// <summary>
    /// The paragraphs, each on one line, also those in list items and quotes. A line is read the way CommonMark reads it: first the items
    /// and quotes that it still belongs to, then what starts in the rest of it, as often as something does ("- > 1. Text").
    /// </summary>
    private static List<string> Blocks(string markdown)
    {
        var blocks = new List<string>();
        var paragraph = new List<string>();

        // The list items and quotes around the text, the outermost first: how far the text of an item is indented, or Quote.
        var around = new List<int>();
        var inTable = false;

        // In a block that is left out as a whole, such as code: whether a line is its last one.
        Func<string, bool>? isLast = null;

        // Ends the paragraph, and the items and quotes that the line doesn't belong to.
        void Close(int depth)
        {
            if (paragraph.Count > 0)
            {
                var text = string.Join(' ', paragraph);
                blocks.Add(around.Count > 0 && around[^1] != Quote ? TaskMark().Replace(text, "") : text);
            }

            paragraph.Clear();
            around.RemoveRange(depth, around.Count - depth);
        }

        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = WithoutTabs(raw);
            var depth = 0;
            while (depth < around.Count && GoesOn(around[depth], ref line))
            {
                depth++;
            }

            var isInside = depth == around.Count;
            inTable &= isInside;
            if (isLast is not null && isInside)
            {
                isLast = isLast(line) ? null : isLast;
                continue;
            }

            // Without the item or quote around it, a block of code ends too.
            isLast = null;
            while (true)
            {
                var text = line.Trim();
                var indent = line.Length - line.TrimStart(' ').Length;
                if (text.Length == 0)
                {
                    Close(depth);
                    inTable = false;
                }
                else if (indent >= 4)
                {
                    // Code, but not in the middle of a paragraph.
                    if (paragraph.Count > 0)
                    {
                        paragraph.Add(WithoutBreak(text));
                    }
                }
                else if (QuoteMark().Match(line) is { Success: true } quote)
                {
                    Close(depth++);
                    around.Add(Quote);
                    (line, isInside, inTable) = (line[quote.Length..], true, false);
                    continue;
                }
                else if (Fence().Match(text) is { Success: true } start)
                {
                    Close(depth);
                    (isLast, inTable) = (end => IsEndOf(start.Value, end), false);
                }
                else if (HtmlBlock().Match(text) is { Success: true } tag)
                {
                    // Code goes on until its closing tag, and other HTML until an empty line.
                    Close(depth);
                    var close = $"</{tag.Groups["code"].Value}>";
                    isLast = tag.Groups["code"].Success ? end => end.Contains(close, StringComparison.OrdinalIgnoreCase) : string.IsNullOrWhiteSpace;
                    (isLast, inTable) = (isLast(text) ? null : isLast, false);
                }
                else if (paragraph.Count > 0 && isInside && Underline().IsMatch(text))
                {
                    // The lines above are a heading.
                    paragraph.Clear();
                }
                else if (Heading().IsMatch(text) || Rule().IsMatch(text))
                {
                    Close(depth);
                    inTable = false;
                }
                else if (ItemMark().Match(line) is { Success: true } item
                    && (paragraph.Count == 0 || !isInside || (item.Length < line.Length && item.Groups["number"].Value is "" or "1")))
                {
                    // Inside a paragraph, "2019. The rest" is a line that was wrapped there, not the start of a list.
                    Close(depth++);
                    around.Add(item.Length);
                    (line, isInside, inTable) = (line[item.Length..], true, false);
                    continue;
                }
                else if (TableRule().IsMatch(text))
                {
                    // The line above names the columns, and the rows go on until an empty line.
                    if (paragraph.Count > 0 && isInside)
                    {
                        paragraph.RemoveAt(paragraph.Count - 1);
                    }

                    Close(depth);
                    inTable = true;
                }
                else if (text[0] == '|' || (paragraph.Count == 0 && LinkTarget().IsMatch(text)))
                {
                    Close(depth);
                }
                else if (!inTable)
                {
                    // A paragraph also goes on in a line that isn't indented like the rest of its item.
                    if (paragraph.Count == 0)
                    {
                        Close(depth);
                    }

                    paragraph.Add(WithoutBreak(text));
                }

                break;
            }
        }

        Close(0);
        return blocks;
    }

    /// <summary>Whether a line still belongs to an item or a quote. Takes the indent of the item, or the mark of the quote, off the line.</summary>
    private static bool GoesOn(int around, ref string line)
    {
        if (around != Quote)
        {
            var isEmpty = string.IsNullOrWhiteSpace(line);
            var goesOn = isEmpty || line.TakeWhile(c => c == ' ').Count() >= around;
            line = isEmpty ? "" : goesOn ? line[around..] : line;
            return goesOn;
        }

        var mark = QuoteMark().Match(line);
        line = line[mark.Length..];
        return mark.Success;
    }

    private static bool IsEndOf(string fence, string line) =>
        line.Trim() is var text && text.StartsWith(fence, StringComparison.Ordinal) && text.Trim(fence[0]).Length == 0
        && line.TakeWhile(c => c == ' ').Count() < 4;

    /// <summary>A backslash at the end of a line is a line break.</summary>
    private static string WithoutBreak(string text) => text.EndsWith('\\') ? text[..^1].TrimEnd() : text;

    /// <summary>With spaces for each tab, up to the next multiple of four columns.</summary>
    private static string WithoutTabs(string line)
    {
        for (var at = line.IndexOf('\t', StringComparison.Ordinal); at >= 0; at = line.IndexOf('\t', StringComparison.Ordinal))
        {
            line = line[..at] + new string(' ', 4 - (at % 4)) + line[(at + 1)..];
        }

        return line;
    }

    private static string WithoutMarks(string text)
    {
        var held = new List<string>();
        string Hold(string kept)
        {
            held.Add(kept);
            return $"{Held}{held.Count - 1}{Held}";
        }

        text = Escape().Replace(CodeSpan().Replace(text.Replace(Held.ToString(), "", StringComparison.Ordinal), m => Hold(m.Groups[2].Value.Trim())), m => Hold(m.Groups[1].Value));
        text = Image().Replace(text, "");
        text = Link().Replace(text, "$1");
        text = HtmlTag().Replace(Address().Replace(text, "$1"), m => m.Groups["break"].Success ? " " : "");
        for (var before = ""; before != text;)
        {
            // Bold inside italic takes two rounds.
            before = text;
            text = Underscored().Replace(Starred().Replace(Struck().Replace(text, "$1"), "$2"), "$2");
        }

        text = HeldPlace().Replace(text, m => held[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]);
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// The full stop of "Contoso Ltd." can be the end of a sentence or not. Two sentences in one are still word for word, and half of one
    /// isn't worth quoting, so it never ends one.
    /// </summary>
    private static IEnumerable<string> SentencesOf(string paragraph)
    {
        var sentence = new StringBuilder();
        foreach (var part in PostingText.Sentences(paragraph))
        {
            sentence.Append(sentence.Length > 0 ? " " : "").Append(part.Trim());
            if (!CompanyForm().IsMatch(part))
            {
                yield return sentence.ToString();
                sentence.Clear();
            }
        }

        yield return sentence.ToString();
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"^ {0,3}> ?")]
    private static partial Regex QuoteMark();

    /// <summary>Not "```code``` in a sentence".</summary>
    [GeneratedRegex(@"^(?:`{3,}(?!.*`)|~{3,})")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^(?:=+|-+)$")]
    private static partial Regex Underline();

    [GeneratedRegex(@"^#{1,6}(?:[ \t]|$)")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(?:(?:\*[ \t]*){3,}|(?:-[ \t]*){3,}|(?:_[ \t]*){3,})$")]
    private static partial Regex Rule();

    /// <summary>The line under the names of a table's columns: "--- | :---:". A line of dashes without "|" isn't one.</summary>
    [GeneratedRegex(@"^(?=.*\|)\|?[ \t]*:?-+:?[ \t]*(?:\|[ \t]*:?-+:?[ \t]*)*\|?$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"^\[[^\]]+\]:[ \t]")]
    private static partial Regex LinkTarget();

    /// <summary>With the spaces up to the text, or with one when the text is a block of code, which starts four spaces further.</summary>
    [GeneratedRegex(@"^ {0,3}(?:[-*+]|(?<number>\d{1,9})[.)])(?:$| {1,4}(?=[^ ])| )")]
    private static partial Regex ItemMark();

    /// <summary>The checkbox of a list item.</summary>
    [GeneratedRegex(@"^\[[ xX]\][ ]+")]
    private static partial Regex TaskMark();

    [GeneratedRegex(@"(?<!`)(`+)(?!`)(.+?)(?<!`)\1(?!`)")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])")]
    private static partial Regex Escape();

    [GeneratedRegex(@"!\[[^\]]*\](?:\((?:[^()]|\([^()]*\))*\)|\[[^\]]*\])")]
    private static partial Regex Image();

    /// <summary>"[the plan](https://example.com)" and "[the plan][1]". A footnote, "[^1]", has no words of its own.</summary>
    [GeneratedRegex(@"\[\^[^\]]+\]|\[([^\[\]]+)\](?:\((?:[^()]|\([^()]*\))*\)|\[[^\]]*\])")]
    private static partial Regex Link();

    [GeneratedRegex(@"<((?:https?://|mailto:)[^<>\s]+)>")]
    private static partial Regex Address();

    /// <summary>A line that starts with a tag for a block, up to the ones that GitHub's folded sections use.</summary>
    [GeneratedRegex(@"^<(?:(?<code>pre|script|style|textarea)|/?(?:blockquote|center|details|div|dl|dt|dd|figure|figcaption|h[1-6]|hr|iframe|li|ol|p|picture|pre|script|section|style|summary|table|tbody|td|textarea|th|thead|tr|ul))(?=[\s/>]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlock();

    /// <summary>The tags inside a sentence, but not the type in List&lt;string&gt;.</summary>
    [GeneratedRegex(@"</?(?:(?<break>br)|a|abbr|b|code|del|em|i|img|ins|kbd|mark|q|s|small|span|strong|sub|sup|u)(?:\s[^<>]*|/)?>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~")]
    private static partial Regex Struck();

    [GeneratedRegex(@"(\*{1,3})(?=[^\s*])(.+?)(?<=[^\s*])\1(?!\*)")]
    private static partial Regex Starred();

    /// <summary>Not the underscores in a name such as order_line_total.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])(_{1,3})(?=[^\s_])(.+?)(?<=[^\s_])\1(?![\p{L}\p{N}_])")]
    private static partial Regex Underscored();

    [GeneratedRegex("\uE000(\\d+)\uE000")]
    private static partial Regex HeldPlace();

    [GeneratedRegex(@"\b(?:Inc|Ltd|Corp|Co|LLC|No)\.$")]
    private static partial Regex CompanyForm();
}
