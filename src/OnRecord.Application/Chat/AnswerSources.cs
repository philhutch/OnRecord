using OnRecord.Application.Queries;
using OnRecord.Application.Text;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Chat;

/// <summary>
/// Collects the roles and projects one answer's lookups returned, then picks the ones the answer is about. Deterministic:
/// no model is asked which records it used.
/// <list type="bullet">
/// <item>A project fetched on its own with <c>get_project</c> is a source when the answer names it or draws on it
/// (<see cref="RecordWording"/>), so a project the model opened and didn't use is left out.</item>
/// <item>A role or project that came back in a list (<c>find_evidence</c>, <c>match_requirements</c>,
/// <c>list_experience</c>, <c>get_overview</c>) is a source only when the answer names it: the project's title, or
/// at least half its words, or the role's employer (and its job title too, when several roles share the employer).
/// A whole title wins over a partial one, and over a shorter title found only inside it; words inside a title named
/// whole don't count toward another title, and a
/// job title inside a longer one at the same employer ("Developer" in "Senior Developer") doesn't name that role.</item>
/// <item>A role is left out when a project under it is already a source, since the project's section sits inside the
/// role's.</item>
/// </list>
/// Sources come in the order the answer names them, then any looked-up project it doesn't name, the one it draws on
/// most first.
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

    private readonly RecordWording _wording;
    private readonly Dictionary<string, Project> _projects;
    private readonly Dictionary<string, Role> _roles;
    private readonly ILookup<string, Role> _rolesByEmployer;
    private readonly List<string> _projectIds = [];
    private readonly HashSet<string> _lookedUp = new(StringComparer.Ordinal);
    private readonly List<string> _roleIds = [];

    public AnswerSources(KnowledgeBase knowledge, RecordWording wording)
    {
        _wording = wording;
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
            case Overview overview:
                foreach (var listed in overview.Roles)
                {
                    // The overview's role history carries no ids; employer and title pick the role out.
                    var role = _roles.Values.FirstOrDefault(r =>
                        string.Equals(r.Employer, listed.Employer, StringComparison.Ordinal)
                        && string.Equals(r.Title, listed.Title, StringComparison.Ordinal));
                    if (role is not null)
                    {
                        AddRole(role.Id);
                    }
                }

                break;
            case IEnumerable<ExperienceEntry> experience:
                foreach (var entry in experience)
                {
                    AddRole(entry.RoleId);
                }

                break;
        }

        AddProjects(ListedProjects(result));
    }

    /// <summary>The projects a lookup's result lists with only their title and summary.</summary>
    public static IEnumerable<string> ListedProjects(object? result) => result switch
    {
        SkillEvidence evidence => evidence.Projects.Select(p => p.Id),
        RequirementsMatch match => match.Projects.Select(p => p.Id),
        Overview overview => overview.Highlights.Select(p => p.Id),
        IEnumerable<ExperienceEntry> experience => experience.SelectMany(e => e.Projects).Select(p => p.Id),
        _ => [],
    };

    /// <summary>
    /// The sources for <paramref name="answer"/>, at most <paramref name="max"/>. The <paramref name="question"/> only
    /// decides between projects that back the answer equally well.
    /// </summary>
    public IReadOnlyList<ChatSource> For(string answer, string question, int max)
    {
        if (max <= 0 || string.IsNullOrWhiteSpace(answer))
        {
            return [];
        }

        // Whole titles first. Their spans are then reserved, so a partial match made only of words inside another
        // project's whole title ("Order platform" inside "Order platform migration") doesn't count.
        var kept = _wording.WholeTitles(answer, _projectIds);
        var exact = kept.GroupBy(k => k.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Min(k => k.Start), StringComparer.Ordinal);
        var reserved = kept.Select(k => (k.Start, k.End)).ToList();

        var found = new List<(int Position, int Rank, int Order, ChatSource Source, string RoleId)>();
        var positions = _projectIds.ToDictionary(
            id => id,
            id => exact.TryGetValue(id, out var whole) ? (At: whole, Rank: 0) : (At: PartlyNamedAt(answer, _projects[id].Title, reserved), Rank: 1),
            StringComparer.Ordinal);
        var named = _projectIds.Where(id => positions[id].At >= 0).ToList();
        var behind = _wording.ProjectsBehind(answer, _lookedUp, named, tied => NamedIn(question, tied)).ToList();
        foreach (var id in _projectIds)
        {
            var project = _projects[id];
            var (position, rank) = positions[id];
            var strength = behind.IndexOf(id);
            if (position >= 0 || strength >= 0)
            {
                // A project the answer doesn't name goes after the named ones, the one it draws on most first.
                var (at, order) = position >= 0 ? (position, found.Count) : (int.MaxValue, strength);
                found.Add((at, rank, order, new ChatSource(ChatSourceKind.Project, project.Id, project.Title), project.RoleId));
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
                found.Add((position, 0, found.Count, new ChatSource(ChatSourceKind.Role, role.Id, $"{role.Title}, {role.Employer}"), role.Id));
            }
        }

        return found
            .OrderBy(f => f.Position)
            .ThenBy(f => f.Rank)
            .ThenBy(f => f.Order)
            .Take(max)
            .Select(f => f.Source)
            .ToList();
    }

    /// <summary>Those of the projects the question names: by whole title if it does that for any, otherwise in part.</summary>
    private List<string> NamedIn(string question, IReadOnlyList<string> ids)
    {
        var titles = _wording.WholeTitles(question, _projectIds);
        var whole = ids.Where(id => titles.Any(t => t.Id == id)).ToList();
        var reserved = titles.Select(t => (t.Start, t.End)).ToList();
        return whole.Count > 0 ? whole : ids.Where(id => PartlyNamedAt(question, _projects[id].Title, reserved) >= 0).ToList();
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
        // title names it, and its place orders the roles. A title inside a longer sibling title ("Developer" in
        // "Senior Developer") doesn't count there.
        var siblings = _rolesByEmployer[employer].ToList();
        if (siblings.Count > 1)
        {
            var longer = siblings
                .Where(r => r.Title.Trim().Length > role.Title.Trim().Length)
                .SelectMany(r => TermMatcher.IndexesOfTerm(answer, r.Title).Select(i => (Start: i, End: i + r.Title.Trim().Length)))
                .ToList();
            return TermMatcher.IndexesOfTerm(answer, role.Title)
                .Where(i => !longer.Any(span => i >= span.Start && i + role.Title.Trim().Length <= span.End))
                .DefaultIfEmpty(-1)
                .First();
        }

        return at;
    }

    /// <summary>
    /// Where the answer names a title in its own words: at least half the title's words (and two or more), as in "the
    /// order platform migration" for "Live migration of the order platform". Words inside a <paramref name="reserved"/>
    /// span (another title named whole) don't count. -1 when it doesn't.
    /// </summary>
    internal static int PartlyNamedAt(string answer, string title, IReadOnlyList<(int Start, int End)> reserved)
    {
        var words = Words(title).Where(w => !MinorWords.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count < 2)
        {
            return -1;
        }

        var positions = words
            .Select(w => TermMatcher.IndexesOfTerm(answer, w)
                .Where(i => !reserved.Any(span => i >= span.Start && i + w.Length <= span.End))
                .DefaultIfEmpty(-1)
                .First())
            .Where(i => i >= 0)
            .ToList();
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
