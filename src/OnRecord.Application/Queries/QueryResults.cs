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

/// <summary>
/// One project in full. <see cref="Start"/> and <see cref="End"/> are when the person worked on the project; the
/// <see cref="Role"/> it belongs to carries the employer and the role's own period. A role can end in a promotion to a later role at the same employer.
/// </summary>
public sealed record ProjectDetail(
    string Id,
    string Title,
    string RoleId,
    MonthYear? Start,
    MonthYear? End,
    IReadOnlyList<string> Skills,
    string Summary,
    string Story,
    ProjectRole? Role);

/// <summary>The role a project sits under: employer, job title and the role's period.</summary>
public sealed record ProjectRole(string Employer, string Title, string Period);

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
/// One category of skills, in the order the skills file first uses it. <see cref="RecordQueries.ListSkills"/> groups by category so
/// the category isn't repeated on every skill.
/// </summary>
public sealed record SkillCategory(string Category, IReadOnlyList<SkillListing> Skills);

/// <summary>
/// A skill as <c>list_skills</c> shows it: the name and aliases <c>find_evidence</c> and <c>match_requirements</c>
/// accept, how many projects show it (0 means listed without evidence), and its caveat. <see cref="Aliases"/> is null
/// when there are none, to keep the list short.
/// </summary>
public sealed record SkillListing(string Name, IReadOnlyList<string>? Aliases, int ProjectCount, string? Note);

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
/// compares the name or term with the requirement. <see cref="Status"/> is the skill's own, because a requirement with one
/// evidenced skill can name another that no project shows. <see cref="Note"/> is the skill's own caveat, such as how deep
/// the experience goes.
/// </summary>
public sealed record MatchedSkill(string Name, EvidenceStatus Status, string? MatchedTerm, string? Note);

/// <summary>
/// A line of text with every place in it that names a skill, and every project that shows one of those skills, best first.
/// </summary>
public sealed record LineMatch(IReadOnlyList<SkillPlace> Places, IReadOnlyList<ShowingProject> Projects);

/// <summary>
/// One place that names a skill on record. Two places can share some words: "Microsoft Azure SQL" names both Microsoft Azure
/// and Azure SQL.
/// </summary>
public sealed record SkillPlace(int Start, int Length, string Skill, EvidenceStatus Status, string? Note);

/// <summary>A project, and which of a line's skills it shows. It is no evidence for the others.</summary>
public sealed record ShowingProject(string Id, string Title, IReadOnlyList<string> Skills);

public enum QuestionCandidateKind
{
    /// <summary>An approved FAQ answer. If its question is what was asked, give the reply word for word.</summary>
    ApprovedAnswer,

    /// <summary>A declined topic. If the question is really on it, give the reply and nothing more on the topic.</summary>
    DeclinedTopic,
}

/// <summary>
/// The approved answers and declined topics a question's keywords point to, approved answers first. Each is a candidate
/// that the caller confirms against the question before using it. An empty list means: answer from the record.
/// </summary>
public sealed record QuestionCheck(string Question, IReadOnlyList<QuestionCandidate> Candidates);

/// <summary>
/// One approved answer or declined topic. <see cref="MatchedKeyword"/> is the keyword (or FAQ question) found in the
/// question, <see cref="Reply"/> the text to give word for word. <see cref="FaqQuestion"/> is set for an approved answer
/// and <see cref="DeclinedTopic"/> for a declined one: compare it with what was asked. <see cref="Triggered"/> means the
/// question contains one of the entry's trigger words, so the reply is given word for word without checking the fit.
/// </summary>
public sealed record QuestionCandidate(
    QuestionCandidateKind Kind,
    string MatchedKeyword,
    string Reply,
    string? FaqQuestion,
    string? DeclinedTopic,
    bool Triggered = false);

/// <summary>
/// What the chat's <c>check_question</c> gives instead of a <see cref="QuestionCheck"/> when the whole question is one of a
/// small-talk reply's phrases, which happens when the model translated a visitor's greeting, thanks or goodbye.
/// </summary>
internal sealed record SmallTalkCheck(string Question, string ApprovedReply, string Note);

/// <summary>
/// The quick overview of the person, built from the record alone so it is the same every time: who they are, the work
/// to feature, core skills and a one-line role history. A front end chooses which parts to show; for example, a site
/// may leave <see cref="Availability"/> off its card and give it only when asked.
/// </summary>
public sealed record Overview(
    string Name,
    string Headline,
    string Location,
    string WorkSetup,
    string Availability,
    string Summary,
    ProfilePhoto? Photo,
    IReadOnlyList<ProjectSummary> Highlights,
    IReadOnlyList<string> CoreSkills,
    IReadOnlyList<OverviewRole> Roles,
    DateOnly LastUpdated);

/// <summary>One role in the overview's role history, newest first.</summary>
public sealed record OverviewRole(string Employer, string Title, string Period);
