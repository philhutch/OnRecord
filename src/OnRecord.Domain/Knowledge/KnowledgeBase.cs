namespace OnRecord.Domain.Knowledge;

/// <summary>
/// Everything a person has put on the record. Nothing outside this model is ever shown to visitors or AI tools.
/// </summary>
public sealed record KnowledgeBase(
    Profile Profile,
    IReadOnlyList<Role> Roles,
    IReadOnlyList<Education> Education,
    IReadOnlyList<Project> Projects,
    IReadOnlyList<Skill> Skills,
    IReadOnlyList<FaqEntry> Faq,
    DisclosurePolicy Policy);

public sealed record Profile(
    string Name,
    string Headline,
    string Location,
    string Summary,
    WorkPreferences WorkPreferences,
    ContactInfo Contact,
    IReadOnlyList<ProfileLink> Links,
    DateOnly LastUpdated)
{
    /// <summary>An optional photo of the person, shown next to their name.</summary>
    public ProfilePhoto? Photo { get; init; }

    /// <summary>Project ids to feature on the overview card, in order. Empty means the newest projects.</summary>
    public IReadOnlyList<string> Highlights { get; init; } = [];

    /// <summary>Skill names to show as core skills on the overview card, in order. Empty means the best-evidenced skills.</summary>
    public IReadOnlyList<string> CoreSkills { get; init; } = [];

    /// <summary>
    /// Language the knowledge folder is written in, as a supported BCP-47 tag (defaults to <c>en</c>).
    /// </summary>
    public string Language { get; init; } = LanguageTags.Default;
}

/// <summary>A photo of the person. <see cref="Path"/> is relative to the knowledge folder.</summary>
public sealed record ProfilePhoto(string Path, string Alt);

public sealed record WorkPreferences(IReadOnlyList<string> TargetRoles, string WorkSetup, string Availability);

public sealed record ContactInfo(string Email, string? Note);

public sealed record ProfileLink(string Label, Uri Url);

/// <summary>A job held at one employer. <see cref="End"/> is null for a current role.</summary>
public sealed record Role(
    string Id,
    string Employer,
    string Title,
    MonthYear Start,
    MonthYear? End,
    string? Location,
    string Summary,
    IReadOnlyList<string> ProjectIds)
{
    public bool IsCurrent => End is null;
}

public sealed record Education(string Institution, string Credential, int? Year);

/// <summary>
/// One piece of work, told as "what" and "how". <see cref="Story"/> is Markdown.
/// </summary>
public sealed record Project(
    string Id,
    string Title,
    string RoleId,
    MonthYear? Start,
    MonthYear? End,
    IReadOnlyList<string> Skills,
    string Summary,
    string Story);

/// <summary>A skill, the other names it goes by, and the projects that show it.</summary>
public sealed record Skill(
    string Name,
    string Category,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> EvidenceProjectIds,
    string? Note)
{
    /// <summary>
    /// Names for this skill (its own name, or additional names not in <see cref="Aliases"/>) that match in free text
    /// only with the exact same letter casing, so an ordinary word such as "REST" or "authorization" isn't matched
    /// when written in lowercase. Direct lookups by skill name still ignore case.
    /// </summary>
    public IReadOnlyList<string> MatchCase { get; init; } = [];

    /// <summary>Every distinct name for this skill (its own name, aliases, and any additional match-case names).</summary>
    public IEnumerable<string> Names =>
        Aliases
            .Prepend(Name)
            .Concat(MatchCase
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim())
                .Where(m => !string.Equals(m, (Name ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// An approved answer to a common question. <see cref="Keywords"/> find it as a candidate the assistant confirms;
/// a message that contains one of its <see cref="Triggers"/> always gets this answer, word for word.
/// </summary>
public sealed record FaqEntry(string Question, string Answer, IReadOnlyList<string> Keywords, IReadOnlyList<string>? Triggers = null)
{
    public IReadOnlyList<string> Triggers { get; init; } = Triggers ?? [];
}

/// <summary>How answers are worded, and which topics are declined.</summary>
public sealed record DisclosurePolicy(
    NarrativeVoice Voice,
    string UnknownAnswer,
    IReadOnlyList<DeclinedTopic> DeclinedTopics)
{
    /// <summary>Approved replies to greetings, thanks and goodbyes, matched exactly and never sent to a model.</summary>
    public IReadOnlyList<SmallTalkReply> SmallTalk { get; init; } = [];
}

public enum NarrativeVoice
{
    ThirdPerson,
    FirstPerson,
}

/// <summary>A topic the assistant won't discuss, and the reply it gives instead.</summary>
public sealed record DeclinedTopic(string Topic, IReadOnlyList<string> Keywords, string Response);

/// <summary>
/// An approved reply to small talk, such as a greeting. A message gets <see cref="Reply"/> when it is one of
/// <see cref="Phrases"/>, ignoring case, punctuation and spacing (see <see cref="NormalizePhrase"/>).
/// </summary>
public sealed record SmallTalkReply(string Name, IReadOnlyList<string> Phrases, string Reply)
{
    /// <summary>
    /// Lowercase words separated by single spaces. Spaces, punctuation and symbols all separate words: "Hi!", "hi :)" and
    /// " HI " all become "hi", and "bye-bye" becomes "bye bye". Apostrophes are dropped without a break, so "that's all"
    /// becomes "thats all".
    /// </summary>
    public static string NormalizePhrase(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new System.Text.StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (space && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (c is not ('\'' or '\u2018' or '\u2019'))
            {
                // Spaces and other punctuation separate words ("bye-bye" is "bye bye"); apostrophes don't ("that's").
                space = true;
            }
        }

        return builder.ToString();
    }
}
