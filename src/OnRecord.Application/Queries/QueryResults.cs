using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Queries;

public sealed record ExperienceEntry(
    string RoleId,
    string Employer,
    string Title,
    string Period,
    string? Location,
    string Summary,
    IReadOnlyList<RoleProject> Projects);

/// <summary>A project listed under its role, so the employer isn't repeated.</summary>
public sealed record RoleProject(string Id, string Title, string? Period, string Summary);

public sealed record ProjectSummary(string Id, string Title, string Employer, string? Period, string Summary);

public enum EvidenceStatus
{
    /// <summary>The skill is on record and at least one project shows it.</summary>
    Evidenced,

    /// <summary>The skill is listed, but no project on record shows it.</summary>
    ListedWithoutEvidence,

    /// <summary>Nothing on record matches.</summary>
    NotOnRecord,
}

/// <summary>
/// A skill and every project that shows it, best first. This is the full list that
/// <see cref="RequirementMatch.MoreProjects"/> points to.
/// </summary>
public sealed record SkillEvidence(
    string Query,
    EvidenceStatus Status,
    SkillSummary? Skill,
    IReadOnlyList<ProjectSummary> Projects);

/// <summary>A skill without its aliases and evidence ids, which the query and the project list already cover.</summary>
public sealed record SkillSummary(string Name, string Category, string? Note);

/// <summary>
/// The answer to a list of job requirements. Each project appears once in <see cref="Projects"/>, in the order the
/// requirements first cite it, and requirements refer to projects by id, because broad skills such as C# would
/// otherwise repeat the same projects under every requirement.
/// </summary>
public sealed record RequirementsMatch(
    IReadOnlyList<RequirementMatch> Requirements,
    IReadOnlyList<ProjectSummary> Projects);

/// <summary>
/// A requirement and the evidence on record for it. <see cref="ProjectIds"/> holds the best projects only: those showing
/// the most matched skills first, then the newest. <see cref="MoreProjects"/> counts the ones left out, or is null when
/// none were; <c>find_evidence</c> on each skill lists them all.
/// </summary>
public sealed record RequirementMatch(
    string Requirement,
    EvidenceStatus Status,
    IReadOnlyList<MatchedSkill> Skills,
    IReadOnlyList<string> ProjectIds,
    int? MoreProjects);

/// <summary>
/// A skill found in a requirement. <see cref="MatchedTerm"/> is the part of the requirement that matched when it differs
/// from the skill's name, such as an alias ("Azure" for "Microsoft Azure"); it is null when the name itself matched.
/// Either way the match can be only part of the requirement ("Kubernetes" in "Kubernetes operators"), so a caller
/// compares the name or term with the requirement. <see cref="Note"/> is the skill's own caveat, such as how deep
/// the experience goes.
/// </summary>
public sealed record MatchedSkill(string Name, string? MatchedTerm, string? Note);

public enum QuestionCheckOutcome
{
    /// <summary>An approved FAQ answer matches. Give <see cref="QuestionCheck.Reply"/> word for word.</summary>
    ApprovedAnswer,

    /// <summary>The question is on a declined topic. Give <see cref="QuestionCheck.Reply"/> and nothing more on it.</summary>
    Declined,

    /// <summary>Neither matches, so answer from the record.</summary>
    NoMatch,
}

/// <summary>
/// What to do with a question before answering it. <see cref="Reply"/> is the approved answer or the declined topic's
/// response, and is null when nothing matched. <see cref="MatchedKeyword"/> is the keyword (or FAQ question) that matched.
/// <see cref="FaqQuestion"/> is set for an approved answer and <see cref="DeclinedTopic"/> for a declined one.
/// </summary>
public sealed record QuestionCheck(
    string Question,
    QuestionCheckOutcome Outcome,
    string? Reply,
    string? MatchedKeyword,
    string? FaqQuestion,
    string? DeclinedTopic);
