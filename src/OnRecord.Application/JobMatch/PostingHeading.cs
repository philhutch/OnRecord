using System.Text.RegularExpressions;

namespace OnRecord.Application.JobMatch;

/// <summary>What a part of a posting is about.</summary>
internal enum SectionKind
{
    /// <summary>The lines above the first heading.</summary>
    None,

    Required,
    NiceToHave,
    Duties,

    /// <summary>The company, the benefits, how to apply, legal statements, and what a job site adds.</summary>
    Other,

    /// <summary>A heading in words that aren't on the lists. The lines under it decide.</summary>
    Unknown,
}

/// <summary>A heading, or a line that leads into a list in other words: "Here's who we're looking for:".</summary>
/// <param name="IsKnown">All of its words are on the lists, so it says nothing that a visitor could miss.</param>
/// <param name="HasText">It also says something itself: "Requirements: 5+ years of C#".</param>
internal readonly partial record struct PostingHeading(SectionKind Kind, bool IsKnown = false, bool HasText = false)
{
    private const int MaxKnownWords = 12;
    private const int MaxLeadInWords = 25;
    private const int MaxOtherWords = 8;

    /// <summary>The heading that a line is, or null for a line that only says something.</summary>
    /// <param name="namesASkill">Whether a text names a skill on record. A line that does is never an unknown heading.</param>
    public static PostingHeading? Of(IReadOnlyList<PostingLine> lines, int index, Func<string, bool> namesASkill)
    {
        var line = lines[index];
        var next = index + 1 < lines.Count ? lines[index + 1] : null;
        if (line.IsBullet)
        {
            // Some postings head their lists with a bullet: "• What you bring:". Any other bullet is part of a list, and so is a
            // nice-to-have one with a list inside it, because the requirements can go on below that.
            return line.LeadsIn && next is { IsBullet: true } && KindOf(line.Words) is { } listKind && !(listKind == SectionKind.NiceToHave && next.IsUnder(line))
                ? new PostingHeading(listKind, IsKnown: true)
                : null;
        }

        // "Remote" and "Location: Seattle" say one thing, and the list goes on below them.
        if (IsFact(line.Text))
        {
            return null;
        }

        var isSentence = line.Text[^1] == '.' && !line.LeadsIn && line.WordCount > 4;
        if (!isSentence && line.WordCount <= MaxKnownWords && KindOf(line) is { } kind)
        {
            return new PostingHeading(kind, IsKnown: true);
        }

        if (!line.LeadsIn && KindBeforeColon(line.Text) is { } inlineKind)
        {
            return new PostingHeading(inlineKind, IsKnown: true, HasText: true);
        }

        if (!isSentence && StartsWithAName(line))
        {
            return new PostingHeading(SectionKind.Other);
        }

        var isAbove = line.LeadsIn || line.IsMarked || (next is { IsBullet: true } && !line.EndsSentence);
        if (isAbove && line.WordCount <= MaxLeadInWords && LeadInKind(line) is { } leadInKind)
        {
            // "Strong experience with C# in at least two of these:" is a requirement as well.
            var asks = leadInKind is SectionKind.Required or SectionKind.NiceToHave && (line.Text.Any(char.IsAsciiDigit) || namesASkill(line.Text));
            return new PostingHeading(leadInKind, HasText: asks);
        }

        // In a text without bullets, a short line between two blank ones, with a list under it.
        isAbove |= line.AfterBlank && !line.EndsSentence && next is { AfterBlank: true } && index + 2 < lines.Count && !lines[index + 2].AfterBlank;
        return isAbove && line.WordCount <= MaxOtherWords && !line.Has(PostingPhrases.Requirement) && !line.Has(PostingPhrases.SameList) && !namesASkill(line.Text)
            ? new PostingHeading(SectionKind.Unknown)
            : null;
    }

    /// <summary>The kind of a text that is a heading and nothing else, or null: "What you'll bring", but not "Strong SQL skills".</summary>
    /// <param name="words">The text as in <see cref="PostingLine.Words"/>.</param>
    public static SectionKind? KindOf(string words)
    {
        var heading = words.Trim();
        if (PostingPhrases.Headings.TryGetValue(heading, out var kind))
        {
            return kind;
        }

        var telling = Telling(heading);
        bool Any(HashSet<string> list) => telling.Exists(list.Contains);
        bool Has(string[] phrases) => phrases.Any(p => words.Contains($" {p} ", StringComparison.Ordinal));
        if (telling.Count == 0
            || !telling.TrueForAll(PostingPhrases.AllHeadings.Contains)
            || (Any(PostingPhrases.Praise) && !telling.Exists(w => w is "have" or "haves"))

            // "Travel required" says something itself.
            || (Any(PostingPhrases.Fact) && telling.Contains("required") && telling.TrueForAll(w => w == "required" || PostingPhrases.Fact.Contains(w))))
        {
            return null;
        }

        // "Skills (not required)" are nice-to-haves. "Essential and desirable skills" are both, and each line can still say which it is.
        var other = Any(PostingPhrases.OtherHeading);
        var notRequired = Has(PostingPhrases.NotRequired);
        var nice = notRequired || Any(PostingPhrases.NiceToHaveHeading);
        var both = nice && !notRequired && !other && Has(PostingPhrases.RequiredBesideNiceToHave);

        // "Compensation and bonus" is about pay, "Nice to have, or willing to learn" isn't about what you learn there, and
        // "Skills and responsibilities" has skills.
        return nice && !both && (!other || words.Contains(" to have ", StringComparison.Ordinal)) ? SectionKind.NiceToHave
            : both || Any(PostingPhrases.RequiredHeading) ? SectionKind.Required
            : other ? SectionKind.Other
            : SectionKind.Duties;
    }

    /// <summary>The kind of the heading that a line starts with: "Requirements: 5+ years of C#".</summary>
    public static SectionKind? KindBeforeColon(string text) =>
        text.IndexOf(':') is > 0 and var colon ? KindOf(PostingText.WordsOf(text[..colon])) : null;

    /// <summary>One fact about the job: "Location: Seattle", or "Full-time, permanent".</summary>
    public static bool IsFact(string text)
    {
        if (text.IndexOf(':') is > 0 and var colon && colon < text.Length - 1)
        {
            var telling = Telling(PostingText.WordsOf(text[..colon]).Trim());
            return telling.Exists(PostingPhrases.Fact.Contains) && telling.TrueForAll(w => PostingPhrases.Fact.Contains(w) || PostingPhrases.DutiesHeading.Contains(w));
        }

        return Telling(PostingText.WordsOf(text).Trim()) is { Count: > 0 } words && words.TrueForAll(PostingPhrases.SetUp.Contains);
    }

    /// <summary>A label such as "Other", or a number: nothing that a record could show.</summary>
    public static bool SaysNothing(PostingLine line) => !line.Text.Any(char.IsLetter) || Telling(line.Words).Count == 0;

    private static SectionKind? KindOf(PostingLine line) => KindOf(line.Words) ?? KindOf(PostingText.WordsOf(InBrackets().Replace(line.Text, " ")));

    private static SectionKind? LeadInKind(PostingLine line)
    {
        foreach (var (kind, phrases) in PostingPhrases.LeadIns)
        {
            if (line.Has(phrases))
            {
                return kind;
            }
        }

        return null;
    }

    private static List<string> Telling(string heading) =>
        heading.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !PostingPhrases.HeadingFiller.Contains(w)).ToList();

    /// <summary>"About Contoso" and "Why Contoso?", but not "About five years of experience".</summary>
    private static bool StartsWithAName(PostingLine line) =>
        line.WordCount <= MaxOtherWords
        && !line.Has(PostingPhrases.Requirement)
        && PostingPhrases.OtherHeadingStart.Any(start => line.Words.StartsWith($" {start} ", StringComparison.Ordinal)
            && line.Text.Length > start.Length + 1 && char.IsUpper(line.Text[start.Length + 1]));

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex InBrackets();
}
