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
            return line.LeadsIn && next is { IsBullet: true } && InKnownWords(line, namesASkill) is { } list && !(list.Kind == SectionKind.NiceToHave && next.IsUnder(line))
                ? list
                : null;
        }

        // "Remote" and "Location: Seattle" say one thing, and the list goes on below them.
        if (IsFact(line.Text))
        {
            return null;
        }

        // "Accessibility" can be a skill on record, and then a list without bullets can have it as one of its lines.
        var isAbove = line.LeadsIn || line.IsMarked || (next is { IsBullet: true } && !line.EndsSentence);
        if (!isAbove && !line.EndsSentence && next is not { EndsSentence: true } && IsOneSkill(line.Text, namesASkill))
        {
            return null;
        }

        var isSentence = line.Text[^1] == '.' && !line.LeadsIn && line.WordCount > 4;
        if (!isSentence && InKnownWords(line, namesASkill) is { } known)
        {
            return known;
        }

        if (!line.LeadsIn && KindBeforeColon(line.Text) is { } inlineKind)
        {
            return new PostingHeading(inlineKind, IsKnown: true, HasText: true);
        }

        if (!isSentence && StartsWithAName(line))
        {
            return new PostingHeading(SectionKind.Other);
        }

        if (isAbove && line.WordCount <= MaxLeadInWords && LeadInKind(line) is { } leadInKind)
        {
            return new PostingHeading(leadInKind, HasText: Asks(line, leadInKind, namesASkill));
        }

        // In a text without bullets, a short line between two blank ones, with a list under it.
        isAbove |= line.AfterBlank && !line.EndsSentence && next is { AfterBlank: true } && index + 2 < lines.Count && !lines[index + 2].AfterBlank;
        return isAbove && line.WordCount <= MaxOtherWords && !line.Has(PostingPhrases.Requirement) && !line.Has(PostingPhrases.SameList) && !namesASkill(line.Text)
            ? new PostingHeading(SectionKind.Unknown)
            : null;
    }

    /// <summary>The kind of a line that is a heading and nothing else, or null: "What you'll bring", but not "Strong SQL skills".</summary>
    /// <param name="words">The line as in <see cref="PostingLine.Words"/>.</param>
    public static SectionKind? KindOf(string words) => IsStatement(words) ? null : KindOfLabel(words);

    /// <summary>The same for the part of a line before its colon: "Hiring experience: 2+ years".</summary>
    private static SectionKind? KindOfLabel(string words)
    {
        var heading = words.Trim();
        if (PostingPhrases.Headings.TryGetValue(heading, out var kind))
        {
            return kind;
        }

        var telling = Telling(heading);
        bool Any(HashSet<string> list) => telling.Exists(list.Contains);
        if (telling.Count == 0
            || heading.Count(c => c == ' ') >= MaxKnownWords
            || !telling.TrueForAll(PostingPhrases.AllHeadings.Contains)
            || (Any(PostingPhrases.Praise) && !telling.Exists(w => w is "have" or "haves") && !words.Contains(" if ", StringComparison.Ordinal)))
        {
            return null;
        }

        // "Skills (not required)" are nice-to-haves. "Essential and desirable skills" are both, and each line can still say which it is.
        var other = Any(PostingPhrases.OtherHeading);
        var notRequired = PostingText.Has(words, PostingPhrases.NotRequired);
        var nice = notRequired || Any(PostingPhrases.NiceToHaveHeading);
        var both = nice && !notRequired && !other && PostingText.Has(words, PostingPhrases.RequiredBesideNiceToHave);

        // "Compensation and bonus" is about pay, "Nice to have, or willing to learn" isn't about what you learn there, and
        // "Skills and responsibilities" has skills.
        return nice && !both && (!other || words.Contains(" to have ", StringComparison.Ordinal)) ? SectionKind.NiceToHave
            : both || Any(PostingPhrases.RequiredHeading) ? SectionKind.Required
            : other ? SectionKind.Other
            : SectionKind.Duties;
    }

    /// <summary>The kind of the heading that a line starts with: "Requirements: 5+ years of C#".</summary>
    public static SectionKind? KindBeforeColon(string text) =>
        ColonOf(text) is > 0 and var colon ? KindOfLabel(PostingText.WordsOf(text[..colon])) ?? KindOfLabel(WordsOutsideBrackets(text[..colon])) : null;

    /// <summary>The place of the first colon outside brackets, or -1.</summary>
    public static int ColonOf(string text) => InBrackets().Replace(text, b => new string(' ', b.Length)).IndexOf(':');

    /// <summary>One fact about the job: "Location: Seattle", "Full-time, permanent" or "Contract position".</summary>
    public static bool IsFact(string text)
    {
        if (ColonOf(text) is > 0 and var colon && colon < text.Length - 1)
        {
            var telling = Telling(WordsOutsideBrackets(text[..colon]));
            return telling.Exists(PostingPhrases.Fact.Contains) && telling.TrueForAll(w => PostingPhrases.Fact.Contains(w) || PostingPhrases.DutiesHeading.Contains(w));
        }

        var words = Telling(PostingText.WordsOf(text));
        return words.Exists(PostingPhrases.SetUp.Contains) && words.TrueForAll(w => PostingPhrases.SetUp.Contains(w) || PostingPhrases.Job.Contains(w));
    }

    /// <summary>A label such as "Other", or a number: nothing that a record could show.</summary>
    public static bool SaysNothing(PostingLine line) => !line.Text.Any(char.IsLetter) || Telling(line.Words).Count == 0;

    /// <summary>
    /// The heading in known words that a line is. What it says in brackets isn't on the lists, so a visitor has to see it: "Required skills
    /// (C#, Azure SQL)", "Requirements (please read before applying)".
    /// </summary>
    private static PostingHeading? InKnownWords(PostingLine line, Func<string, bool> namesASkill) =>
        KindOf(line.Words) is { } kind ? new PostingHeading(kind, IsKnown: true)
        : KindOf(WordsOutsideBrackets(line.Text)) is { } outside ? new PostingHeading(outside, HasText: Asks(line, outside, namesASkill))
        : null;

    /// <summary>
    /// Whether a heading asks for something itself: "Strong experience with C# in at least two of these:", "Experience (5+ years)",
    /// "Required skills (Kafka, Terraform)".
    /// </summary>
    private static bool Asks(PostingLine line, SectionKind kind, Func<string, bool> namesASkill) =>
        namesASkill(line.Text)
        || (kind is SectionKind.Required or SectionKind.NiceToHave
            && (line.Text.Any(char.IsAsciiDigit) || InBrackets().Matches(line.Text).Any(b => PostingText.Items(b.Value[1..^1]).Count > 1)));

    /// <summary>Whether a heading is one word, and that is a skill on record: "Accessibility", "Accessibility: WCAG 2.2", but not "About accessibility".</summary>
    private static bool IsOneSkill(string text, Func<string, bool> namesASkill)
    {
        var heading = InBrackets().Replace(ColonOf(text) is > 0 and var colon ? text[..colon] : text, " ");
        return PostingPhrases.AllHeadings.Contains(PostingText.WordsOf(heading).Trim()) && namesASkill(heading);
    }

    private static string WordsOutsideBrackets(string text) => PostingText.WordsOf(InBrackets().Replace(text, " "));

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

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex InBrackets();

    /// <summary>
    /// Whether a line says something although all of its words are on the lists: "Hiring experience", which isn't about the company as
    /// "Hiring" is, or one of <see cref="Statement"/>.
    /// </summary>
    private static bool IsStatement(string words) =>
        (words.Trim().Split(' ') is [.., var field, var last] && PostingPhrases.OtherHeading.Contains(field) && PostingPhrases.Field.Contains(last))
        || (Statement().IsMatch(words) && !PostingText.Has(words, PostingPhrases.SameList));

    private const string Predicate =
        "(?:advantage|advantageous|assets?|beneficial|bonus|desirable|expected|mandatory|necessary|needed|optional|plus|preferable|preferred|required)";

    /// <summary>
    /// "Willing to travel", "Must have a licence", "Own our tech stack", "This role requires travel", "Experience in a similar role", "Full
    /// stack experience", "Travel required", "Certification is a plus". A heading in such words says less, as "Experience with" and "Need to
    /// have", or more, as "Skills that are a plus".
    /// </summary>
    [GeneratedRegex(
        @"^ (?:must be )?(?:ability|need|required|willing) to (?!have |succeed )\S"
        + @"|^ (?:you )?must be \S"
        + @"|^ (?:\S+ ){0,5}have (?:an?|own|your) \S"
        + @"|^ (?:build|contribute to|deliver|own|some|work(?:ing)? on) (?!of |your )\S"
        + @"|^ (?!what )(?:\S+ ){0,3}requires? (?!from |of |you )\S"
        + @"|^ (?:\S+ ){0,3}(?:background|certifications?|education|experience|expertise|knowledge|skills) (?:as|in|of|on|with) \S"
        + @"|^ (?:\S+ )?(?:full stack|projects?) (?:background|experience|expertise|knowledge|skills) $"
        + @"|^ (?:\S+ )?(?:certificate|certification|clearance|licen[cs]e|relocation|shift work|sponsorship|travel|visa) (?:(?:an?|not) )*" + Predicate + " $"
        + @"|^ (?!(?:it|these|this) )(?:(?!(?:that|what|who) )\S+ )+(?:are|is|will be|would be) (?:(?:an?|not) )*" + Predicate + " $")]
    private static partial Regex Statement();
}
