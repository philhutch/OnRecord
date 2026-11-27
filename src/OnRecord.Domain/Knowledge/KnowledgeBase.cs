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
    DateOnly LastUpdated);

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
    public IEnumerable<string> Names => Aliases.Prepend(Name);
}

/// <summary>An approved answer to a common question.</summary>
public sealed record FaqEntry(string Question, string Answer, IReadOnlyList<string> Keywords);

/// <summary>How answers are worded, and which topics are declined.</summary>
public sealed record DisclosurePolicy(
    NarrativeVoice Voice,
    string UnknownAnswer,
    IReadOnlyList<DeclinedTopic> DeclinedTopics);

public enum NarrativeVoice
{
    ThirdPerson,
    FirstPerson,
}

/// <summary>A topic the assistant won't discuss, and the reply it gives instead.</summary>
public sealed record DeclinedTopic(string Topic, IReadOnlyList<string> Keywords, string Response);
