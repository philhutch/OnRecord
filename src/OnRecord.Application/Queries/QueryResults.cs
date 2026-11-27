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

public sealed record RequirementMatch(
    string Requirement,
    EvidenceStatus Status,
    IReadOnlyList<string> MatchedSkills,
    IReadOnlyList<ProjectSummary> Projects);
