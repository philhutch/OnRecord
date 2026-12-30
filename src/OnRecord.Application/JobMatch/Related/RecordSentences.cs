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

    /// <summary>The paragraphs and list items, each on one line.</summary>
    private static List<string> Blocks(string markdown)
    {
        var blocks = new List<string>();
        var open = new List<string>();
        var (isItem, isNumbered) = (false, false);
        string? fence = null;
        var inTable = false;

        // Where the text of each list item starts that the line can still belong to, the innermost last.
        var items = new Stack<int>();

        void Close()
        {
            if (open.Count > 0)
            {
                blocks.Add(string.Join(' ', open));
            }

            open.Clear();
            (isItem, isNumbered) = (false, false);
        }

        void LeaveItems(int indent)
        {
            while (items.TryPeek(out var text) && indent < text)
            {
                items.Pop();
            }
        }

        foreach (var raw in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var unquoted = QuoteMark().Replace(raw, "");
            var line = unquoted.Trim();
            var indent = IndentOf(unquoted);
            inTable &= line.Length > 0;
            if (fence is not null)
            {
                fence = line.StartsWith(fence, StringComparison.Ordinal) && line.Trim(fence[0]).Length == 0 ? null : fence;
                continue;
            }

            if (line.Length > 0 && open.Count == 0)
            {
                LeaveItems(indent);

                // Four spaces more than the text around it make a block of code, but not in the middle of a paragraph.
                if (indent >= (items.TryPeek(out var around) ? around : 0) + 4)
                {
                    continue;
                }
            }

            if (TableRule().IsMatch(line))
            {
                // The line above names the columns, and the rows go on until an empty line.
                if (open.Count > 0)
                {
                    open.RemoveAt(open.Count - 1);
                }

                Close();
                inTable = true;
            }
            else if (Fence().Match(line) is { Success: true } start)
            {
                Close();
                fence = start.Value;
                inTable = false;
            }
            else if (Underline().IsMatch(line) && open.Count > 0 && !isItem)
            {
                // The lines above are a heading.
                open.Clear();
            }
            else if (line.Length == 0 || Heading().IsMatch(line) || Rule().IsMatch(line) || line[0] == '|' || LinkTarget().IsMatch(line))
            {
                Close();
                inTable &= line.Length > 0 && line[0] == '|';
            }
            else
            {
                // Inside a paragraph, "2019. The rest" is a line that was wrapped there, not the start of a list.
                if (ItemMark().Match(line) is { Success: true } mark
                    && (open.Count == 0 || isNumbered || mark.Groups["number"].Value is "" or "1"))
                {
                    Close();
                    inTable = false;
                    LeaveItems(indent);
                    items.Push(indent + mark.Groups["mark"].Length);
                    (isItem, isNumbered) = (true, mark.Groups["number"].Success);
                    line = line[mark.Length..];
                }

                if (!inTable)
                {
                    // A backslash at the end is a line break.
                    open.Add(line.EndsWith('\\') ? line[..^1].TrimEnd() : line);
                }
            }
        }

        Close();
        return blocks;
    }

    /// <summary>The columns of white space before a line, where a tab goes on to the next multiple of four.</summary>
    private static int IndentOf(string line) =>
        line.TakeWhile(c => c is ' ' or '\t').Aggregate(0, (column, c) => c == '\t' ? column + 4 - (column % 4) : column + 1);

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
        text = Address().Replace(text, "$1");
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

    [GeneratedRegex(@"^[ \t]{0,3}(?:>[ \t]?)+")]
    private static partial Regex QuoteMark();

    [GeneratedRegex(@"^(?:`{3,}|~{3,})")]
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

    [GeneratedRegex(@"^(?<mark>(?:[-*+]|(?<number>\d{1,9})[.)])(?:[ \t]+|$))(?:\[[ xX]\][ \t]+)?")]
    private static partial Regex ItemMark();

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
