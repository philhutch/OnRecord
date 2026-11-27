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
        var skills = _knowledge.Skills
            .Where(s => s.Names.Any(n => TermMatcher.ContainsTerm(requirement, n)))
            .ToList();

        if (skills.Count == 0)
        {
            return new RequirementMatch(requirement, EvidenceStatus.NotOnRecord, [], []);
        }

        var projects = ProjectsFor(skills);
        var status = projects.Count > 0 ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;
        return new RequirementMatch(requirement, status, skills.Select(s => s.Name).ToList(), projects);
    }

    private List<ProjectSummary> ProjectsFor(IEnumerable<Skill> skills) =>
        skills
            .SelectMany(s => s.EvidenceProjectIds)
            .Distinct(StringComparer.Ordinal)
            .Where(_projectsById.ContainsKey)
            .Select(id => _projectsById[id])
            .OrderByDescending(p => p.End ?? p.Start)
            .Select(Summarize)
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
