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
/// at least half its words, side by side or with a sentence that describes the project
/// (<see cref="RecordWording.Described"/>), or the role's employer (and its job title too, when several roles share the
/// employer).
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
        var described = _wording.Described(answer);
        var positions = _projectIds.ToDictionary(
            id => id,
            id => exact.TryGetValue(id, out var whole) ? (At: whole, Rank: 0) : (At: PartlyNamedAt(answer, id, reserved, described), Rank: 1),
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
        if (whole.Count > 0)
        {
            return whole;
        }

        var reserved = titles.Select(t => (t.Start, t.End)).ToList();
        var described = _wording.Described(question);
        return ids.Where(id => PartlyNamedAt(question, id, reserved, described) >= 0).ToList();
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
    /// Where the text names a project in its own words: at least half the title's words (and two or more), as in "the
    /// order platform migration" for "Live migration of the order platform". Two ordinary words can both be in an answer
    /// by accident, so they have to stand side by side. Words spread over the text count only when one of its sentences
    /// describes the project (<paramref name="described"/>, by project id), and then the place is the first of them in that
    /// sentence, or its start. Words inside a <paramref name="reserved"/> span (another title named whole) don't count. -1 when
    /// it doesn't.
    /// </summary>
    private int PartlyNamedAt(
        string text, string id, IReadOnlyList<(int Start, int End)> reserved, IReadOnlyDictionary<string, (int Start, int End)> described)
    {
        var words = Words(_projects[id].Title).Where(w => !MinorWords.Contains(w)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var needed = Math.Max(2, (words.Count + 1) / 2);
        var hits = words
            .SelectMany(w => TermMatcher.IndexesOfTerm(text, w).Select(i => (Word: w, Start: i, End: i + w.Length)))
            .Where(h => !reserved.Any(span => h.Start >= span.Start && h.End <= span.End))
            .OrderBy(h => h.Start)
            .ToList();
        if (hits.Select(h => h.Word).Distinct(StringComparer.OrdinalIgnoreCase).Count() < needed)
        {
            return -1;
        }

        var sideBySide = -1;
        var run = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var (i, start) = (0, 0); i < hits.Count && sideBySide < 0; i++)
        {
            if (i > 0 && !SideBySide(text, hits[i - 1].End, hits[i].Start))
            {
                run.Clear();
                start = i;
            }

            run.Add(hits[i].Word);
            sideBySide = run.Count >= needed ? hits[start].Start : -1;
        }

        // A run in or before the sentence that describes the project is where it is named. One after it only names it again.
        if (!described.TryGetValue(id, out var sentence) || (sideBySide >= 0 && sideBySide < sentence.End))
        {
            return sideBySide;
        }

        return hits.Select(h => h.Start).Where(i => i >= sentence.Start && i < sentence.End).DefaultIfEmpty(sentence.Start).First();
    }

    /// <summary>
    /// Whether only minor words ("of the") stand between two places, with no new sentence, clause or line. A possessive "'s"
    /// and the marks around bold, italic and code text aren't words.
    /// </summary>
    private static bool SideBySide(string text, int end, int start)
    {
        var between = end < start ? text[end..start] : "";
        if (between.IndexOfAny(['.', '!', '?', ';', ':', ',', '\n']) >= 0)
        {
            return false;
        }

        between = between.Replace('*', ' ').Replace('_', ' ').Replace('`', ' ').Replace('\u2019', '\'').TrimStart();
        return Words(between.StartsWith("'s ", StringComparison.OrdinalIgnoreCase) ? between[3..] : between).All(MinorWords.Contains);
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
