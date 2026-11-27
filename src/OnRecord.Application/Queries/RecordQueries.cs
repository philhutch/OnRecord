using OnRecord.Domain.Knowledge;
using OnRecord.Application.Text;

namespace OnRecord.Application.Queries;

/// <summary>
/// Deterministic lookups over the knowledge base. These back the MCP tools and the chatbot's tools,
/// so both give the same answers. Nothing here calls a language model.
/// </summary>
public sealed class RecordQueries
{
    private readonly KnowledgeBase _knowledge;
    private readonly Dictionary<string, Role> _rolesById;
    private readonly Dictionary<string, Project> _projectsById;

    public RecordQueries(KnowledgeBase knowledge)
    {
        _knowledge = knowledge ?? throw new ArgumentNullException(nameof(knowledge));
        _rolesById = knowledge.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _projectsById = knowledge.Projects.ToDictionary(p => p.Id, StringComparer.Ordinal);
    }

    public Profile GetProfile() => _knowledge.Profile;

    /// <summary>Roles, newest first, each with its projects.</summary>
    public IReadOnlyList<ExperienceEntry> ListExperience() =>
        _knowledge.Roles
            .OrderByDescending(r => r.End is null)
            .ThenByDescending(r => r.End)
            .ThenByDescending(r => r.Start)
            .Select(r => new ExperienceEntry(
                r.Id,
                r.Employer,
                r.Title,
                FormatPeriod(r.Start, r.End),
                r.Location,
                r.Summary,
                r.ProjectIds.Where(_projectsById.ContainsKey).Select(id => Summarize(_projectsById[id])).ToList()))
            .ToList();

    /// <summary>Finds a project by its id, or failing that by words in its title.</summary>
    public Project? GetProject(string idOrTitle)
    {
        if (string.IsNullOrWhiteSpace(idOrTitle))
        {
            return null;
        }

        var key = idOrTitle.Trim();
        return _projectsById.TryGetValue(key, out var byId)
            ? byId
            : _knowledge.Projects.FirstOrDefault(p => p.Title.Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Looks up a skill by name or alias, with the projects that show it.</summary>
    public SkillEvidence FindEvidence(string skillName)
    {
        ArgumentNullException.ThrowIfNull(skillName);
        var query = skillName.Trim();

        var skill = _knowledge.Skills.FirstOrDefault(s =>
            s.Names.Any(n => string.Equals(n.Trim(), query, StringComparison.OrdinalIgnoreCase)));

        if (skill is null)
        {
            return new SkillEvidence(query, EvidenceStatus.NotOnRecord, null, []);
        }

        var projects = ProjectsFor([skill]);
        var status = projects.Count > 0 ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;
        return new SkillEvidence(query, status, skill, projects);
    }

    /// <summary>
    /// Pairs each job requirement with the evidence on record, and says plainly when there is none.
    /// The caller (usually another AI) splits the job description into requirements.
    /// </summary>
    public IReadOnlyList<RequirementMatch> MatchRequirements(IEnumerable<string> requirements)
    {
        ArgumentNullException.ThrowIfNull(requirements);

        return requirements
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Select(MatchRequirement)
            .ToList();
    }

    private RequirementMatch MatchRequirement(string requirement)
    {
        var matches = MatchSkills(requirement);
        if (matches.Count == 0)
        {
            return new RequirementMatch(requirement, EvidenceStatus.NotOnRecord, [], []);
        }

        var projects = ProjectsFor(matches.Select(m => m.Skill).ToList());
        var status = projects.Count > 0 ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;
        return new RequirementMatch(
            requirement,
            status,
            matches.Select(m => new MatchedSkill(m.Skill.Name, m.Term, m.Skill.Note)).ToList(),
            projects);
    }

    /// <summary>
    /// Skills named in the requirement. A longer name wins over a shorter one inside it, so
    /// "Azure SQL" matches the Azure SQL skill, not also SQL Server's "sql" alias or "azure".
    /// </summary>
    private List<(Skill Skill, string Term)> MatchSkills(string requirement)
    {
        var spans = _knowledge.Skills
            .SelectMany(skill => skill.Names
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .SelectMany(name => TermMatcher.IndexesOfTerm(requirement, name)
                    .Select(start => (Skill: skill, Term: requirement.Substring(start, name.Length), Start: start, End: start + name.Length))))
            .ToList();

        bool InsideALongerMatch((Skill Skill, string Term, int Start, int End) span) =>
            spans.Any(other =>
                !ReferenceEquals(other.Skill, span.Skill)
                && other.Start <= span.Start
                && span.End <= other.End
                && other.End - other.Start > span.End - span.Start);

        return spans
            .Where(span => !InsideALongerMatch(span))
            .GroupBy(span => span.Skill)
            .Select(group => (Skill: group.Key, Term: group.MaxBy(span => span.End - span.Start).Term))
            .ToList();
    }

    /// <summary>
    /// Projects that show the given skills: those showing the most of them first, then ongoing work,
    /// then the most recently finished, with undated projects last.
    /// </summary>
    private List<ProjectSummary> ProjectsFor(IReadOnlyCollection<Skill> skills) =>
        skills
            .SelectMany(s => s.EvidenceProjectIds.Distinct(StringComparer.Ordinal))
            .Where(_projectsById.ContainsKey)
            .GroupBy(id => id, StringComparer.Ordinal)
            .Select(group => (Project: _projectsById[group.Key], SkillCount: group.Count()))
            .OrderByDescending(x => x.SkillCount)
            .ThenByDescending(x => x.Project.Start is not null && x.Project.End is null)
            .ThenByDescending(x => x.Project.End ?? x.Project.Start)
            .ThenByDescending(x => x.Project.Start)
            .Select(x => Summarize(x.Project))
            .ToList();

    private ProjectSummary Summarize(Project project)
    {
        var employer = _rolesById.TryGetValue(project.RoleId, out var role) ? role.Employer : project.RoleId;
        var period = project.Start is { } start ? FormatPeriod(start, project.End) : null;
        return new ProjectSummary(project.Id, project.Title, employer, period, project.Summary);
    }

    private static string FormatPeriod(MonthYear start, MonthYear? end) =>
        end is { } finish ? $"{start} to {finish}" : $"{start} to present";
}
