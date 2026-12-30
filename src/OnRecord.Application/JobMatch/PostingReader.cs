using System.Text.RegularExpressions;

namespace OnRecord.Application.JobMatch;

/// <summary>One line of a posting that asks for something, in the posting's own words.</summary>
public sealed record RequirementLine(string Text, bool NiceToHave);

/// <summary>A posting's requirements, and the other lines that say something, both in the posting's order.</summary>
public sealed record PostingRequirements(IReadOnlyList<RequirementLine> Requirements, IReadOnlyList<string> Skipped);

/// <summary>
/// Finds the requirement lines in a pasted job posting, with fixed word lists and no model. No line disappears: it is a
/// requirement, a heading in well-known words, or one of the skipped lines. docs/job-match.md, "Reading a posting", has
/// the rules.
/// </summary>
public sealed partial class PostingReader
{
    private const int MaxBareLineWords = 25;
    private const int MinItemsOnOneLine = 3;

    private readonly Func<string, bool> _namesASkill;
    private readonly List<PostingLine> _lines;
    private readonly List<Section> _sections;
    private readonly bool _hasRequirementsHeading;
    private readonly bool _isBareList;

    private PostingReader(List<PostingLine> lines, Func<string, bool> namesASkill)
    {
        _lines = lines;
        _namesASkill = namesASkill;
        _sections = Sections(lines, namesASkill);
        _hasRequirementsHeading = _sections.Exists(s => s.Kind == SectionKind.Required);
        _isBareList = _sections.TrueForAll(s => s.Kind is SectionKind.None or SectionKind.Unknown)
            && lines.TrueForAll(l => !l.IsBullet && !l.IsPartOfParagraph && l.WordCount <= MaxBareLineWords)

            // "Contoso makes boxes." and nothing else is no list.
            && lines.Exists(l => !l.EndsSentence || Asks(l) || namesASkill(l.Text));
        SettleUnknownSections();
    }

    /// <param name="posting">The text as the visitor pasted it, with or without bullets and headings.</param>
    /// <param name="namesASkill">
    /// Whether a text names a skill on record. It settles doubt, so that a match isn't lost: whether a list under an unknown
    /// heading still belongs to the requirements, and which duties count in a posting that lists nothing else.
    /// </param>
    public static PostingRequirements Read(string posting, Func<string, bool> namesASkill)
    {
        ArgumentNullException.ThrowIfNull(posting);
        ArgumentNullException.ThrowIfNull(namesASkill);

        var lines = PostingText.Lines(posting);
        return new PostingReader(lines is [var only] ? ItemsOnOneLine(only) : lines, namesASkill).Read();
    }

    private PostingRequirements Read()
    {
        var counting = _sections.SelectMany(LinesOfAList).ToHashSet(ReferenceEqualityComparer.Instance);
        if (!_sections.Exists(s => s.Kind == SectionKind.Required && s.Lines.Exists(counting.Contains)))
        {
            counting.UnionWith(_sections.SelectMany(s => s.Lines.Where(l => CountsWithoutAList(s, l))));
        }

        // A posting that only describes the work still shows what it takes.
        if (counting.Count == 0)
        {
            counting.UnionWith(_sections.Where(s => s.Kind == SectionKind.Duties)
                .SelectMany(s => s.Lines.Where(l => (l.IsBullet || !s.HasBullets) && !IsSomethingElse(l))));
        }

        var requirements = new List<RequirementLine>();
        var skipped = new List<string>();
        var placeOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in _sections)
        {
            if (section.Title is { } title)
            {
                skipped.Add(title);
            }

            PostingLine? optional = null;
            PostingLine? aside = null;
            foreach (var line in section.Lines)
            {
                // "Any of these is an asset:" goes for the bullets inside it, and so does "Travel:".
                optional = optional is not null && line.IsUnder(optional) ? optional : line.LeadsIn && IsNiceToHave(line) ? line : null;
                aside = aside is not null && line.IsUnder(aside) ? aside : PostingHeading.LeadsAway(line, _namesASkill) ? line : null;
                if (aside is not null || !counting.Contains(line))
                {
                    skipped.Add(line.Text);
                    continue;
                }

                var isNiceToHave = IsNiceToHave(line, isAmongOthers: section.Kind == SectionKind.NiceToHave || optional is not null);
                if (placeOf.TryAdd(line.Text, requirements.Count))
                {
                    requirements.Add(new RequirementLine(line.Text, isNiceToHave));
                }
                else if (!isNiceToHave)
                {
                    requirements[placeOf[line.Text]] = new RequirementLine(requirements[placeOf[line.Text]].Text, NiceToHave: false);
                }
            }
        }

        return new PostingRequirements(requirements, skipped);
    }

    /// <summary>
    /// The lines that count under a requirements or nice-to-have heading. Every bullet does, but a line without one has to look
    /// like a requirement when there are bullets, because then it is a remark above or below them.
    /// </summary>
    private IEnumerable<PostingLine> LinesOfAList(Section section)
    {
        if (!section.IsRequirements)
        {
            return [];
        }

        // A heading that names a skill on record counts, whatever else it says: "Required skills (C#, pension plans)".
        bool CanCount(PostingLine line) => !IsSomethingElse(line) || (line.IsHeadingToo && _namesASkill(line.Text));

        var lines = section.Lines;
        return section.HasBullets
            ? lines.Where((l, i) => l.IsHeadingToo ? CanCount(l)
                : l.IsBullet ? !(l.LeadsIn && i + 1 < lines.Count && lines[i + 1].IsUnder(l) && !PostingHeading.AsksItself(l, _namesASkill))
                : Asks(l) || (!l.EndsSentence && _namesASkill(l.Text) && !IsSomethingElse(l)))
            : lines.Take(EndOfTheList(lines)).Where(CanCount);
    }

    /// <summary>
    /// Where a list without bullets ends. Its next heading can look like one more requirement, as in "Kafka", "Goodies", "Dental plan",
    /// "Free lunch". Two benefits below the last line that asks for something show that the list is over, with the line above them.
    /// </summary>
    private int EndOfTheList(List<PostingLine> lines)
    {
        var last = lines.FindLastIndex(l => l.IsHeadingToo || Asks(l) || (_namesASkill(l.Text) && !IsSomethingElse(l)));
        var benefits = Enumerable.Range(last + 1, lines.Count - last - 1).Where(i => HasABenefit(lines[i])).Take(2).ToList();
        return benefits.Count < 2 ? lines.Count : Math.Max(last + 1, benefits[0] - 1);
    }

    /// <summary>A line in a posting without a requirements heading.</summary>
    private bool CountsWithoutAList(Section section, PostingLine line) => section.Kind switch
    {
        // "Other duties as required" is one more duty.
        SectionKind.Duties => Asks(line, Sometimes().Replace(line.Words, "")) || (_namesASkill(line.Text) && !IsSomethingElse(line)),
        SectionKind.None when _isBareList => !IsSomethingElse(line) && (line.Has(PostingPhrases.Requirement) || !line.StartsWith(PostingPhrases.AboutTheJob)),
        SectionKind.None => line.IsBullet
            ? !IsSomethingElse(line)
            : Asks(line) || (!line.EndsSentence && line != _lines[0] && _namesASkill(line.Text) && !IsSomethingElse(line)),
        _ => false,
    };

    /// <summary>
    /// Decides what a list under a heading in unknown words is, by what it holds. Below the requirements it ends them, unless
    /// it asks for something or names a skill on record, or such headings divide them: "Requirements", "Backend", a list,
    /// "Frontend", a list.
    /// </summary>
    private void SettleUnknownSections()
    {
        var above = SectionKind.None;
        var isDivided = false;
        foreach (var section in _sections)
        {
            if (section.Kind != SectionKind.Unknown)
            {
                isDivided = section.IsRequirements && section.Lines.TrueForAll(l => l.IsHeadingToo) && (isDivided || !section.GoesOn);
            }
            else
            {
                section.Kind = KindOf(section, above, isDivided);
                isDivided = section.IsRequirements && above is SectionKind.Required or SectionKind.NiceToHave;
            }

            above = section.Kind;
        }
    }

    private SectionKind KindOf(Section section, SectionKind above, bool isDivided)
    {
        // The heading is the list's, and a remark about the company below that says nothing about the list.
        var list = section.HasBullets ? section.Lines.Where(l => l.IsBullet).ToList() : section.Lines;
        var asking = section.Lines.Count(Asks);
        var somethingElse = list.Count(IsSomethingElse);
        if (somethingElse > asking && somethingElse * 3 >= list.Count)
        {
            return SectionKind.Other;
        }

        var naming = section.Lines.Count(l => !Asks(l) && _namesASkill(l.Text));
        if (above is SectionKind.Required or SectionKind.NiceToHave)
        {
            return isDivided || asking + naming > 0 ? above : SectionKind.Other;
        }

        var fitting = _hasRequirementsHeading ? asking : asking + naming;
        return fitting == 0 || fitting * 2 < section.Lines.Count ? above
            : _hasRequirementsHeading ? SectionKind.Required
            : SectionKind.None;
    }

    private static List<Section> Sections(List<PostingLine> lines, Func<string, bool> namesASkill)
    {
        var sections = new List<Section> { new(SectionKind.None, null) };
        for (var i = 0; i < lines.Count; i++)
        {
            var above = sections[^1];
            if (PostingHeading.Of(lines, i, namesASkill) is not { } heading || (i + 1 < lines.Count && above.HasListInside(lines[i], lines[i + 1])))
            {
                above.Lines.Add(lines[i]);
                continue;
            }

            var title = heading.IsKnown || heading.HasText ? null : lines[i].Text;
            sections.Add(new Section(heading.Kind, title) { Heading = lines[i], GoesOn = heading.IsOneMoreLine(lines, i, above.Kind) });
            if (heading.HasText)
            {
                sections[^1].Lines.Add(lines[i] with { IsHeadingToo = true });
            }
        }

        return sections;
    }

    /// <summary>
    /// "C#, Kafka, Terraform" and nothing else: a visitor who pastes only the skills, on one line. Each becomes a bullet, below the
    /// heading that the line starts with. Any other line, such as "Benefits: pension, dental, vacation", stays whole.
    /// </summary>
    private static List<PostingLine> ItemsOnOneLine(PostingLine line)
    {
        var kind = PostingHeading.KindBeforeColon(line.Text);
        var start = kind is null ? 0 : PostingHeading.ColonOf(line.Text) + 1;
        var items = PostingText.Items(line.Text[start..]).ConvertAll(i => new PostingLine(i) { Bullet = "•" });
        if (kind == SectionKind.Other || items.Count < MinItemsOnOneLine)
        {
            return [line];
        }

        return start == 0 ? items : [new PostingLine(line.Text[..start]), .. items];
    }

    private static bool Asks(PostingLine line) => Asks(line, line.Words);

    private static bool Asks(PostingLine line, string words) =>
        (PostingText.Has(words, PostingPhrases.Requirement) || IsAPlus().IsMatch(words)) && !IsSomethingElse(line);

    /// <summary>
    /// Whether a line is a nice-to-have, by its own words or by the list it is in. What it says is required wins, because "You must be
    /// entitled to work in the US." often closes a list of nice-to-haves.
    /// </summary>
    private static bool IsNiceToHave(PostingLine line, bool isAmongOthers = false)
    {
        var isNiceToHave = isAmongOthers || line.Has(PostingPhrases.NiceToHave) || IsAPlus().IsMatch(line.Words)
            || PostingHeading.KindBeforeColon(line.Text) == SectionKind.NiceToHave;

        // Each clause for itself: "You must travel as required", "C# is required, Kafka is not required".
        foreach (var clause in PostingText.Sentences(line.Text).SelectMany(s => ClauseEnd().Split(s)))
        {
            var words = Sometimes().Replace(PostingText.WordsOf(clause), "");
            var rest = NotRequired().Replace(words, "");
            if (PostingText.Has(rest, PostingPhrases.Must))
            {
                return false;
            }

            isNiceToHave |= rest.Length < words.Length;
        }

        return isNiceToHave;
    }

    /// <summary>Whether a line is about the company, pay, benefits, applying or the law, or is only a link or a label.</summary>
    private static bool IsSomethingElse(PostingLine line) =>
        PostingHeading.SaysNothing(line)
        || NotWords().IsMatch(line.Text)
        || UpdateNote().IsMatch(line.Words)
        || PostingHeading.IsFact(line.Text)
        || (Money().IsMatch(line.Text) && (line.Has(PostingPhrases.Pay) || !line.Has(PostingPhrases.Requirement)))
        || ((HasABenefit(line) || line.Has(PostingPhrases.Closing) || line.StartsWith(PostingPhrases.Offered)) && !line.Has(PostingPhrases.SubjectOfTheWork))
        || (line.StartsWith(PostingPhrases.AboutTheCompany) && !line.IsHeadingToo && !line.Has(PostingPhrases.CompanyAsks));

    private static bool HasABenefit(PostingLine line) =>
        PostingPhrases.Benefits.Any(b => line.Has([b]) && !line.Has(PostingPhrases.Field.Select(f => $"{b} {f}")));

    private sealed class Section(SectionKind kind, string? title)
    {
        public SectionKind Kind { get; set; } = kind;

        /// <summary>The heading, when its words could mean something to a visitor.</summary>
        public string? Title { get; } = title;

        /// <summary>The line with the heading, or null for the lines above the first one.</summary>
        public PostingLine? Heading { get; init; }

        /// <summary>The heading is only one more line of the list above: "Education: a degree".</summary>
        public bool GoesOn { get; init; }

        public List<PostingLine> Lines { get; } = [];

        public bool IsRequirements => Kind is SectionKind.Required or SectionKind.NiceToHave;

        public bool HasBullets => Lines.Exists(l => l.IsBullet);

        /// <summary>
        /// Whether a bullet is in this list, and has one inside it: "Education:" or "Travel:" among the requirements. It is no heading then,
        /// because this list goes on below the other one. "Required:" among the nice-to-haves still is.
        /// </summary>
        public bool HasListInside(PostingLine line, PostingLine next) =>
            IsRequirements && next.IsUnder(line) && (Heading is not { IsBullet: true } || line.IsUnder(Heading))
            && !(Kind == SectionKind.NiceToHave && line.Has(PostingPhrases.RequiredBesideNiceToHave));
    }

    /// <summary>"$45 an hour", "90k-110k", "95,000 to 110,000 a year", but not "10,000 to 100,000 users".</summary>
    [GeneratedRegex(
        @"[$€£]\s?\d|\b(?<!,)\d{2,3}(?:\s?k|,\d{3})\b(?!,\d|\+?\s+(?!(?:a|an|annual|annually|base|cad|depending|dollars|eur|gbp|gross|per|plus|usd|yearly)\b)\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Money();

    /// <summary>An email address anywhere, or a line of only web addresses or tags, such as #LI-Hybrid.</summary>
    [GeneratedRegex(@"[^\s@]@[^\s@]+\.\p{L}|^(?:(?:https?://|www\.|#\p{L})\S*(?:\s+|$))+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotWords();

    /// <summary>"Updated 2026", "Last updated: 5 January 2027", "Posted yesterday".</summary>
    [GeneratedRegex(@"^ (?:last )?(?:posted|reposted|revised|updated) (?:\S+ ){0,2}(?:\d|(?:today|yesterday) )")]
    private static partial Regex UpdateNote();

    /// <summary>"Kafka is an asset" and "a big plus", but not "an asset management system".</summary>
    [GeneratedRegex(@" an? (?:\w+ )?(?:advantage|asset|bonus|plus) (?=$|(?:and|as|but|for|here|if|in|not|or|to|when) )")]
    private static partial Regex IsAPlus();

    /// <summary>"Weekend work as required", "travel, where this is needed".</summary>
    [GeneratedRegex(@" (?:as|if|unless|when|where)(?: (?:be|is|it|may|might|otherwise|this)){0,3} (?:mandatory|needed|required)(?= )")]
    private static partial Regex Sometimes();

    private const string RequiredWord =
        "(?:an? (?:\\S+ )?(?:must|prerequisite|requirement)|essential|expected|mandatory|must haves|necessary|needed|prerequisites?|required|requirements?)";

    private const string RequiredWords = RequiredWord + "(?: n?or " + RequiredWord + ")?(?= )";

    /// <summary>What comes behind one of these is another clause: "No sponsorship is available and work authorization is required".</summary>
    private const string Verb = "(?:are|can|did|do|does|had|has|have|is|may|must|should|was|were|will|would)";

    /// <summary>
    /// What an "and" can go on with: "No experience with Kafka and Oracle is required". Without one of these, it starts another clause:
    /// "No agencies, and Kafka is required".
    /// </summary>
    private const string Qualification =
        "(?:background|certification|degree|education|experience|expertise|familiarity|knowledge|qualification|skills|training|understanding)";

    /// <summary>"Kafka is not strictly required", "none of these is a must", but not "no less than five years required".</summary>
    [GeneratedRegex(
        " (?:never|not)(?! only )(?: (?:\\S+ly|all|always|at|be|even|yet))* " + RequiredWords
        + "| (?:neither|no|none|not (?:all|any|each|every|everything|one))(?! (?:fewer|less|matter|more than|only) )"
        + "(?: (?!(?:and|" + Verb + ") )\\S+){0,10}?(?: " + Qualification + "(?: (?!" + Verb + " )\\S+){0,10}?)?"
        + "(?: (?:are|is|was|were|(?:will|would) be))?(?: (?:\\S+ly|all|always|even))? " + RequiredWords)]
    private static partial Regex NotRequired();

    /// <summary>Where one thing that a sentence says ends and the next one starts. A comma in "no Java, Kafka or Oracle required" only divides a list.</summary>
    [GeneratedRegex(
        @"[;:]\s|\s[-–—]\s|\b(?:because|but|so|though|while)\b|,(?![^.;:]{0,80}\b(?:and|nor|or)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClauseEnd();
}
