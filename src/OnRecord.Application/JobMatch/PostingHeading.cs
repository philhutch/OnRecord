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
            // Some postings head their lists with a bullet: "• What you bring:". Any other bullet is part of a list. So is a skill on record,
            // and a nice-to-have one with a list inside it, because the requirements can go on below that.
            return line.LeadsIn && next is { IsBullet: true } && !IsOneSkill(line.Text, namesASkill)
                && InKnownWords(line, namesASkill) is { } list && !(list.Kind == SectionKind.NiceToHave && next.IsUnder(line))
                ? list
                : null;
        }

        // "Remote" and "Location: Seattle" say one thing, and the list goes on below them.
        if (IsFact(line.Text))
        {
            return null;
        }

        // "Accessibility" can be a skill on record, and then a list without bullets can have it as one of its lines.
        var isAbove = StandsAbove(line, next);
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
        isAbove |= line.AfterBlank && !line.EndsSentence && next is { AfterBlank: true } && index + 2 < lines.Count && !lines[index + 2].AfterBlank
            && !IsLastAboveAHeading(lines, index, namesASkill);
        return isAbove && line.WordCount <= MaxOtherWords && !line.Has(PostingPhrases.Requirement) && !line.Has(PostingPhrases.SameList) && !namesASkill(line.Text)
            ? new PostingHeading(SectionKind.Unknown)
            : null;
    }

    /// <summary>
    /// Whether a line with a heading of the same kind as the list it is in is only one more line of that list, as "Education: a degree" and
    /// "Languages (English)" often are. A heading looks like one, or has a blank line above it and none below.
    /// </summary>
    /// <param name="above">What the lines above it are.</param>
    public bool IsOneMoreLine(IReadOnlyList<PostingLine> lines, int index, SectionKind above)
    {
        var next = index + 1 < lines.Count ? lines[index + 1] : null;
        return Kind == above && (HasText || !IsKnown)
            && !StandsAbove(lines[index], next) && !(lines[index].AfterBlank && next is { AfterBlank: false });
    }

    /// <summary>
    /// Whether a line between two blank ones is the last of a list, because another heading follows. When the lines above it have no blank
    /// ones between them, it isn't part of their list.
    /// </summary>
    private static bool IsLastAboveAHeading(IReadOnlyList<PostingLine> lines, int index, Func<string, bool> namesASkill)
    {
        bool IsHeading(int i) =>
            StandsAbove(lines[i], lines[i + 1]) || InKnownWords(lines[i], namesASkill) is not null || KindBeforeColon(lines[i].Text) is not null;
        return IsHeading(index + 1) && (index == 0 || lines[index - 1].AfterBlank || IsHeading(index - 1));
    }

    private static bool StandsAbove(PostingLine line, PostingLine? next) =>
        line.LeadsIn || line.IsMarked || (next is { IsBullet: true } && !line.EndsSentence);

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
    /// The heading in known words that a line is. It is left out only when a visitor misses nothing, so not when it says more in brackets,
    /// or behind a colon or a dash, as "Requirements (please read before applying)" and "Skills (nice to have)" do, and not when a skill on
    /// record is one of the known words: "Required skills (accessibility)".
    /// </summary>
    private static PostingHeading? InKnownWords(PostingLine line, Func<string, bool> namesASkill)
    {
        if (KindOf(line.Words) is not { } kind)
        {
            return KindOf(WordsOutsideBrackets(line.Text)) is { } outside ? new PostingHeading(outside, HasText: Asks(line, outside, namesASkill)) : null;
        }

        // "Requirements: travel" says something as "Requirements: a degree" does. "Requirements: skills and experience" is only a heading.
        if (ColonOf(line.Text) is > 0 and var colon && KindOf(PostingText.WordsOf(line.Text[(colon + 1)..])) is SectionKind.Other)
        {
            return null;
        }

        // Accessibility alone is about something else, but "Bonus (accessibility)" is a nice-to-have.
        var label = LabelOf(line.Text);
        return !namesASkill(line.Text) ? new PostingHeading(kind, IsKnown: PostingText.WordsOf(label) == line.Words)
            : new PostingHeading(namesASkill(label) ? kind : KindOf(PostingText.WordsOf(label)) ?? kind, HasText: true);
    }

    /// <summary>Whether a line above a list says that the list is about something else than requirements: "Travel:", but no skill on record.</summary>
    public static bool LeadsAway(PostingLine line, Func<string, bool> namesASkill) =>
        line.LeadsIn && InKnownWords(line, namesASkill) is { Kind: SectionKind.Duties or SectionKind.Other } && !namesASkill(line.Text);

    /// <summary>
    /// Whether a line above a list asks for something itself: "5+ years of experience with:", "Education (a degree)", "Required skills
    /// (Kafka, Terraform)", "Tech stack: Kafka, Terraform...", or a skill on record.
    /// </summary>
    public static bool AsksItself(PostingLine line, Func<string, bool> namesASkill) =>
        namesASkill(line.Text)
        || line.Has(PostingPhrases.Credentials)
        || SomeYears().IsMatch(line.Text)
        || InBrackets().Matches(line.Text).Any(b => IsListOfNames(b.Value[1..^1]))
        || (ColonOf(line.Text) is > 0 and var colon && IsListOfNames(line.Text[(colon + 1)..].Trim()));

    /// <summary>The same for a heading, but "What you'll do (first two years)" asks for nothing.</summary>
    private static bool Asks(PostingLine line, SectionKind kind, Func<string, bool> namesASkill) =>
        kind is SectionKind.Required or SectionKind.NiceToHave ? AsksItself(line, namesASkill) : namesASkill(line.Text);

    /// <summary>
    /// "Kafka, message queues", "kafka, terraform" or "Kafka and Terraform", but not "remote friendly, flexible start", "Hybrid, Seattle" or
    /// "Nobody Has All of This, and That's Fine". One name alone could be anything: "Requirements (Backend)".
    /// </summary>
    private static bool IsListOfNames(string text) =>
        PostingText.Items(BetweenNames().Replace(text, ",")) is { Count: > 1 } items
        && items.TrueForAll(i => !IsFact(i) && !SaysNothing(new PostingLine(i)))
        && !PostingText.Has(PostingText.WordsOf(text), PostingPhrases.Remark)
        && (items.TrueForAll(i => !i.Contains(' ')) || Name().IsMatch(text));

    /// <summary>Whether a heading is one word, and that is a skill on record: "Accessibility", "Accessibility: WCAG 2.2", but not "About accessibility".</summary>
    private static bool IsOneSkill(string text, Func<string, bool> namesASkill) =>
        LabelOf(text) is var label && PostingPhrases.AllHeadings.Contains(PostingText.WordsOf(label).Trim()) && namesASkill(label);

    /// <summary>What a line says outside brackets, before its colon or dash.</summary>
    private static string LabelOf(string text) => BehindTheLabel().Replace(InBrackets().Replace(text, " "), "");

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

    [GeneratedRegex(@"(?::|\s[-–—]\s).*$")]
    private static partial Regex BehindTheLabel();

    /// <summary>"Experience (5+)" and "at least one year", but not "50+ colleagues" or "this year".</summary>
    [GeneratedRegex(@"\d\s?\+(?!\s?\w)|\b(?:1\s?\+?|one)[\s-]?(?:year|yr)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SomeYears();

    /// <summary>A sign or a capital that shows a name. The one at the start of a remark doesn't: "Updated weekly, see below".</summary>
    [GeneratedRegex(@"[#+]|\p{Lu}{2}|(?<!^)\p{Lu}\w|^\p{Lu}[^\s,;|]*[,;|]")]
    private static partial Regex Name();

    /// <summary>The "and" in "Kafka and Terraform", but not in "research and development".</summary>
    [GeneratedRegex(@"(?<=(?:^|\s)\p{Lu}\S+)\s+(?:and|or|&)\s+(?=\p{Lu})")]
    private static partial Regex BetweenNames();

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
