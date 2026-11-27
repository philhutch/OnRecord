using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Queries;

public sealed record ExperienceEntry(
    string RoleId,
    string Employer,
    string Title,
    string Period,
    string? Location,
    string Summary,
    IReadOnlyList<ProjectSummary> Projects);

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

public sealed record SkillEvidence(
    string Query,
    EvidenceStatus Status,
    Skill? Skill,
    IReadOnlyList<ProjectSummary> Projects);

/// <summary>
/// A requirement and the evidence on record for it. <see cref="Projects"/> lists the projects that show the
/// most matched skills first, then the newest.
/// </summary>
public sealed record RequirementMatch(
    string Requirement,
    EvidenceStatus Status,
    IReadOnlyList<MatchedSkill> MatchedSkills,
    IReadOnlyList<ProjectSummary> Projects);

/// <summary>
/// A skill found in a requirement. <see cref="MatchedTerm"/> is the part of the requirement that matched, so a caller can
/// see when only part of the requirement did (for example "Azure" in "Azure Kubernetes Service").
/// <see cref="Note"/> is the skill's own caveat, such as how deep the experience goes.
/// </summary>
public sealed record MatchedSkill(string Name, string MatchedTerm, string? Note);
