using OnRecord.Application.Queries;
using OnRecord.Application.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// Collects the roles and projects one answer's lookups returned, then picks the ones the answer is about. Deterministic:
/// no model is asked which records it used.
/// <list type="bullet">
/// <item>A project fetched on its own with <c>get_project</c> is always a source.</item>
/// <item>A role or project that came back in a list (<c>find_evidence</c>, <c>match_requirements</c>,
/// <c>list_experience</c>, <c>get_overview</c>) is a source only when the answer names it: the project's title, or
/// at least half its words, or the role's employer (and its job title too, when several roles share the employer).</item>
/// <item>A role is left out when a project under it is already a source, since the project's section sits inside the
/// role's.</item>
/// </list>
/// Sources come in the order the answer names them, then any looked-up project it doesn't name.
/// </summary>
internal sealed class AnswerSources
{
    private static readonly HashSet<string> MinorWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "as", "at", "by", "for", "from", "in", "into", "its", "of", "on", "or", "the", "to", "via", "with",
    };

    private static readonly HashSet<string> CompanySuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "co", "company", "corp", "corporation", "gmbh", "inc", "incorporated", "limited", "llc", "llp", "ltd", "plc",
    };

    private readonly Dictionary<string, Project> _projects;
    private readonly Dictionary<string, Role> _roles;
    private readonly ILookup<string, Role> _rolesByEmployer;
    private readonly List<string> _projectIds = [];
    private readonly HashSet<string> _lookedUp = new(StringComparer.Ordinal);
    private readonly List<string> _roleIds = [];

    public AnswerSources(KnowledgeBase knowledge)
    {
        _projects = knowledge.Projects.ToDictionary(p => p.Id, StringComparer.Ordinal);
        _roles = knowledge.Roles.ToDictionary(r => r.Id, StringComparer.Ordinal);
        _rolesByEmployer = knowledge.Roles.ToLookup(r => EmployerName(r.Employer), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Adds the records in one successful lookup's result.</summary>
    public void Add(object? result)
    {
        switch (result)
        {
            case ProjectDetail project:
                AddProject(project.Id);
                _lookedUp.Add(project.Id);
                break;
            case SkillEvidence evidence:
                AddProjects(evidence.Projects.Select(p => p.Id));
                break;
            case RequirementsMatch match:
                AddProjects(match.Projects.Select(p => p.Id));
                break;
            case Overview overview:
                AddProjects(overview.Highlights.Select(p => p.Id));
                break;
            case IEnumerable<ExperienceEntry> experience:
                foreach (var entry in experience)
                {
                    AddRole(entry.RoleId);
                    AddProjects(entry.Projects.Select(p => p.Id));
                }

                break;
        }
    }

    /// <summary>The sources for <paramref name="answer"/>, at most <paramref name="max"/>.</summary>
    public IReadOnlyList<ChatSource> For(string answer, int max)
    {
        if (max <= 0 || string.IsNullOrWhiteSpace(answer))
        {
            return [];
        }

        var found = new List<(int Position, int Order, ChatSource Source, string RoleId)>();
        foreach (var id in _projectIds)
        {
            var project = _projects[id];
            var position = NamedAt(answer, project.Title);
            if (position >= 0 || _lookedUp.Contains(id))
            {
                var at = position >= 0 ? position : int.MaxValue;
                found.Add((at, found.Count, new ChatSource(ChatSourceKind.Project, project.Id, project.Title), project.RoleId));
            }
        }

        var coveredRoles = found.Select(f => f.RoleId).ToHashSet(StringComparer.Ordinal);
        var candidateRoles = _roleIds.Concat(_projectIds.Select(id => _projects[id].RoleId)).Distinct(StringComparer.Ordinal);
        foreach (var roleId in candidateRoles)
        {
            if (coveredRoles.Contains(roleId) || !_roles.TryGetValue(roleId, out var role))
            {
                continue;
            }

            var position = RoleNamedAt(answer, role);
            if (position >= 0)
            {
                found.Add((position, found.Count, new ChatSource(ChatSourceKind.Role, role.Id, $"{role.Title}, {role.Employer}"), role.Id));
            }
        }

        return found
            .OrderBy(f => f.Position)
            .ThenBy(f => f.Order)
            .Take(max)
            .Select(f => f.Source)
            .ToList();
    }

    private void AddProjects(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            AddProject(id);
        }
    }

    private void AddProject(string id)
    {
        if (_projects.ContainsKey(id) && !_projectIds.Contains(id, StringComparer.Ordinal))
        {
            _projectIds.Add(id);
        }
    }

    private void AddRole(string id)
    {
        if (_roles.ContainsKey(id) && !_roleIds.Contains(id, StringComparer.Ordinal))
        {
            _roleIds.Add(id);
        }
    }

    private int RoleNamedAt(string answer, Role role)
    {
        var employer = EmployerName(role.Employer);
        var at = FirstIndex(answer, role.Employer);
        if (at < 0)
        {
            at = FirstIndex(answer, employer);
        }

        if (at < 0)
        {
            return -1;
        }

        // With several roles at one employer, the employer alone doesn't say which one the answer means, so the job
        // title names it, and its place orders the roles.
        if (_rolesByEmployer[employer].Count() > 1)
        {
            return FirstIndex(answer, role.Title);
        }

        return at;
    }

    /// <summary>
    /// Where the answer names a title: the whole title, or at least half its words (and two or more) when
    /// the answer words it differently, as in "the order platform migration" for "Live migration of the order
    /// platform". -1 when it doesn't.
    /// </summary>
    internal static int NamedAt(string answer, string title)
    {
        var whole = FirstIndex(answer, title);
        if (whole >= 0)
        {
            return whole;
        }

        var words = Words(title).Where(w => !MinorWords.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count < 2)
        {
            return -1;
        }

        var positions = words.Select(w => FirstIndex(answer, w)).Where(i => i >= 0).ToList();
        return positions.Count >= 2 && positions.Count * 2 >= words.Count ? positions.Min() : -1;
    }

    /// <summary>The employer without a trailing company form, so "Contoso Ltd." is named by "Contoso".</summary>
    internal static string EmployerName(string employer)
    {
        var words = Words(employer).ToList();
        while (words.Count > 1 && CompanySuffixes.Contains(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }

    private static IEnumerable<string> Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim(',', ';', ':', '.', '!', '?', '(', ')', '"', '\'', '/', '-'))
            .Where(w => w.Length > 0);

    private static int FirstIndex(string text, string term) =>
        TermMatcher.IndexesOfTerm(text, term).DefaultIfEmpty(-1).First();
}
