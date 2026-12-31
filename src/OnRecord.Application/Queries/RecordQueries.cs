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

    /// <summary>How many projects the overview features when the profile doesn't choose them.</summary>
    public const int DefaultHighlights = 3;

    /// <summary>How many core skills the overview lists when the profile doesn't choose them.</summary>
    public const int DefaultCoreSkills = 8;

    /// <summary>
    /// The quick overview, for an overview card or the top of a resume page. Highlights are the profile's
    /// <c>highlights</c> in order, or else the <see cref="DefaultHighlights"/> newest projects. Core skills are the
    /// profile's <c>coreSkills</c> in order, or else the <see cref="DefaultCoreSkills"/> skills shown by the most
    /// projects (file order breaks ties), leaving out skills with no project.
    /// </summary>
    public Overview GetOverview()
    {
        var profile = _knowledge.Profile;
        var highlights = profile.Highlights.Count > 0
            ? profile.Highlights.Where(_projectsById.ContainsKey).Select(id => _projectsById[id])
            : NewestFirst(_knowledge.Projects).Take(DefaultHighlights);

        var coreSkills = profile.CoreSkills.Count > 0
            ? profile.CoreSkills.Select(name => name.Trim())
                .Select(name => _knowledge.Skills.FirstOrDefault(s => string.Equals(s.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))?.Name.Trim() ?? name)
            : _knowledge.Skills
                .Select((skill, order) => (Skill: skill, Order: order, Count: skill.EvidenceProjectIds.Distinct(StringComparer.Ordinal).Count(_projectsById.ContainsKey)))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Order)
                .Take(DefaultCoreSkills)
                .Select(x => x.Skill.Name.Trim());

        return new Overview(
            profile.Name,
            profile.Headline,
            profile.Location,
            profile.WorkPreferences.WorkSetup,
            profile.WorkPreferences.Availability,
            profile.Summary,
            profile.Photo,
            highlights.Select(Summarize).ToList(),
            coreSkills.ToList(),
            RolesNewestFirst().Select(r => new OverviewRole(r.Employer, r.Title, FormatPeriod(r.Start, r.End))).ToList(),
            profile.LastUpdated);
    }

    /// <summary>
    /// The approved small-talk reply for a message such as "Hi!" or "thanks", or null. The whole message must be one of
    /// the reply's phrases, ignoring case, punctuation and spacing, so "hi, what does Jordan do?" is not small talk.
    /// </summary>
    public SmallTalkReply? MatchSmallTalk(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var normalized = SmallTalkReply.NormalizePhrase(message);
        return normalized.Length == 0
            ? null
            : _knowledge.Policy.SmallTalk.FirstOrDefault(reply =>
                reply.Phrases.Any(phrase => string.Equals(SmallTalkReply.NormalizePhrase(phrase), normalized, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The FAQ entry whose trigger the message contains as a whole word or phrase, or null. Triggers are for words that
    /// should always get one approved answer, whatever else the message asks. With several, the longest trigger wins,
    /// then file order.
    /// </summary>
    public (FaqEntry Entry, string Trigger)? MatchTrigger(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = message.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        foreach (var match in Matches(_knowledge.Faq, entry => entry.Triggers, text))
        {
            return match;
        }

        return null;
    }

    private IEnumerable<Role> RolesNewestFirst() =>
        _knowledge.Roles
            .OrderByDescending(r => r.End is null)
            .ThenByDescending(r => r.End)
            .ThenByDescending(r => r.Start);

    /// <summary>Ongoing projects first, then the most recently finished, with undated projects last in file order.</summary>
    private static IEnumerable<Project> NewestFirst(IEnumerable<Project> projects) =>
        projects
            .OrderByDescending(p => p.Start is not null && p.End is null)
            .ThenByDescending(p => p.End ?? p.Start)
            .ThenByDescending(p => p.Start);

    /// <summary>Roles, newest first, each with its projects.</summary>
    public IReadOnlyList<ExperienceEntry> ListExperience() =>
        RolesNewestFirst()
            .Select(r => new ExperienceEntry(
                r.Id,
                r.Employer,
                r.Title,
                FormatPeriod(r.Start, r.End),
                r.Location,
                r.Summary,
                r.ProjectIds
                    .Where(_projectsById.ContainsKey)
                    .Select(id => _projectsById[id])
                    .Select(p => new RoleProject(p.Id, p.Title, PeriodOf(p), p.Summary))
                    .ToList()))
            .ToList();

    /// <summary>
    /// Finds a project by its id (in any case), or failing that by a title containing the exact text, or failing that
    /// by words from its title and id. The words can come in any order and skip words in between, so "order migration"
    /// and "migration live" both find "Live migration of the order platform to Azure SQL". A word of four or more
    /// letters may be the start of a longer one ("migr" finds "migration"); a shorter word must match whole. A query
    /// with symbols such as "#" or "+" (like "F#" or "C++") skips the word search, since stripping them changes its meaning.
    /// </summary>
    public Project? GetProject(string idOrTitle)
    {
        if (string.IsNullOrWhiteSpace(idOrTitle))
        {
            return null;
        }

        var key = idOrTitle.Trim();
        if (_projectsById.TryGetValue(key, out var byId))
        {
            return byId;
        }

        var byIdIgnoringCase = _knowledge.Projects.FirstOrDefault(p => string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase));
        if (byIdIgnoringCase is not null)
        {
            return byIdIgnoringCase;
        }

        var byPhrase = _knowledge.Projects.FirstOrDefault(p => p.Title.Contains(key, StringComparison.OrdinalIgnoreCase));
        if (byPhrase is not null)
        {
            return byPhrase;
        }

        if (key.IndexOfAny(['#', '+']) >= 0)
        {
            return null;
        }

        var wanted = Words(key);
        return wanted.Count == 0
            ? null
            : _knowledge.Projects.FirstOrDefault(p =>
            {
                var words = Words(p.Title).Concat(Words(p.Id)).ToList();
                return wanted.All(w => words.Any(word => MatchesWord(word, w)));
            });
    }

    /// <summary>The shortest query word that may match the start of a longer word.</summary>
    private const int MinimumPrefixLength = 4;

    private static bool MatchesWord(string word, string wanted) =>
        wanted.Length >= MinimumPrefixLength
            ? word.StartsWith(wanted, StringComparison.Ordinal)
            : word == wanted;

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

        var projects = RankProjects([skill]).Select(p => Summarize(p.Project)).ToList();
        var status = projects.Count > 0 ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;
        return new SkillEvidence(query, status, new SkillSummary(skill.Name, skill.Category, skill.Note), projects);
    }

    /// <summary>
    /// Every skill on record, grouped by category in file order, with its aliases, how many projects show it and its
    /// note. A caller checks this list for the names the record uses before asking <see cref="FindEvidence"/> about one,
    /// so a skill isn't reported as not on record just because it was worded differently.
    /// </summary>
    public IReadOnlyList<SkillCategory> ListSkills() =>
        _knowledge.Skills
            .GroupBy(s => s.Category.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new SkillCategory(
                group.Key,
                group.Select(s =>
                {
                    var aliases = s.Names.Skip(1).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList();
                    return new SkillListing(
                        s.Name.Trim(),
                        aliases.Count == 0 ? null : aliases,
                        s.EvidenceProjectIds.Distinct(StringComparer.Ordinal).Count(_projectsById.ContainsKey),
                        s.Note);
                }).ToList()))
            .ToList();

    /// <summary>Education, most recent first, with undated entries last in file order.</summary>
    public IReadOnlyList<Education> ListEducation() =>
        _knowledge.Education
            .OrderByDescending(e => e.Year.HasValue)
            .ThenByDescending(e => e.Year)
            .ToList();

    /// <summary>The number of projects <see cref="MatchRequirements"/> cites per requirement unless asked for more.</summary>
    public const int DefaultProjectsPerRequirement = 3;

    /// <summary>
    /// Pairs each job requirement with the evidence on record, and says plainly when there is none.
    /// The caller (usually another AI) splits the job description into requirements. Each requirement cites at most
    /// <paramref name="projectsPerRequirement"/> projects, best first, and the projects are listed once for all of them.
    /// </summary>
    public RequirementsMatch MatchRequirements(
        IEnumerable<string> requirements,
        int projectsPerRequirement = DefaultProjectsPerRequirement)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentOutOfRangeException.ThrowIfLessThan(projectsPerRequirement, 1);

        var matches = requirements
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => MatchRequirement(r.Trim(), projectsPerRequirement))
            .ToList();

        var projects = matches
            .SelectMany(m => m.ProjectIds)
            .Distinct(StringComparer.Ordinal)
            .Select(id => Summarize(_projectsById[id]))
            .ToList();

        return new RequirementsMatch(matches, projects);
    }

    private RequirementMatch MatchRequirement(string requirement, int projectsPerRequirement)
    {
        var matches = MatchSkills(requirement);
        if (matches.Count == 0)
        {
            return new RequirementMatch(requirement, EvidenceStatus.NotOnRecord, [], [], null);
        }

        var ranked = RankProjects(matches.Select(m => m.Skill).ToList());
        var status = ranked.Count > 0 ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;
        var left = ranked.Count - projectsPerRequirement;
        return new RequirementMatch(
            requirement,
            status,
            matches
                .Select(m => new MatchedSkill(
                    m.Skill.Name,
                    StatusOf(m.Skill),
                    string.Equals(m.Term, m.Skill.Name, StringComparison.OrdinalIgnoreCase) ? null : m.Term,
                    m.Skill.Note))
                .ToList(),
            ranked.Take(projectsPerRequirement).Select(p => p.Project.Id).ToList(),
            left > 0 ? left : null);
    }

    /// <summary>
    /// What is on record for one line of a job posting. It finds the same skills as <see cref="MatchRequirements"/>, and also says where in
    /// the line each one is and which project shows which. Every project is listed. Those showing the most of the line's skills come
    /// first, except that each skill with evidence has a project ahead of any that add nothing new.
    /// </summary>
    /// <param name="closeness">
    /// How close each project is to the line, by project id. It decides between projects that show equally many of the skills. Without
    /// it, the newest goes first.
    /// </param>
    public LineMatch MatchLine(string line, IReadOnlyDictionary<string, double>? closeness = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        var places = PlacesIn(line).OrderBy(p => p.Start).ThenByDescending(p => p.Length).ToList();
        return new LineMatch(
            places.Select(p => new SkillPlace(p.Start, p.Length, p.Skill.Name, StatusOf(p.Skill), p.Skill.Note)).ToList(),
            ProjectsShowing(places.Select(p => p.Skill).Distinct().ToList(), closeness));
    }

    /// <summary>Every project that shows one of these skills, in the order of <see cref="MatchLine"/>.</summary>
    internal IReadOnlyList<ShowingProject> ProjectsShowing(IReadOnlyCollection<Skill> skills, IReadOnlyDictionary<string, double>? closeness = null) =>
        EverySkillFirst(RankProjects(skills, closeness))
            .Select(p => new ShowingProject(p.Project.Id, p.Project.Title, p.Skills.Select(s => s.Name).ToList()))
            .ToList();

    /// <summary>A line's match without the given skills, with its projects ordered for the skills that remain.</summary>
    internal LineMatch WithoutSkills(LineMatch match, IReadOnlySet<string> excluded, IReadOnlyDictionary<string, double>? closeness = null)
    {
        var places = match.Places.Where(p => !excluded.Contains(p.Skill)).ToList();
        if (places.Count == match.Places.Count)
        {
            return match;
        }

        var skills = places.Select(p => p.Skill)
            .Distinct(StringComparer.Ordinal)
            .Select(name => _knowledge.Skills.First(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
            .ToList();
        return new LineMatch(places, ProjectsShowing(skills, closeness));
    }

    /// <summary>
    /// Moves projects up so that every skill has one near the top: again and again the one that shows the most skills not shown yet,
    /// or the best of those that show equally many. The rest follow in their order.
    /// </summary>
    private static IEnumerable<(Project Project, List<Skill> Skills)> EverySkillFirst(List<(Project Project, List<Skill> Skills)> ranked)
    {
        var rest = ranked.ToList();
        var notShown = ranked.SelectMany(p => p.Skills).ToHashSet();
        while (notShown.Count > 0)
        {
            var next = rest.MaxBy(p => p.Skills.Count(notShown.Contains));
            rest.Remove(next);
            notShown.ExceptWith(next.Skills);
            yield return next;
        }

        foreach (var project in rest)
        {
            yield return project;
        }
    }

    private EvidenceStatus StatusOf(Skill skill) =>
        skill.EvidenceProjectIds.Any(_projectsById.ContainsKey) ? EvidenceStatus.Evidenced : EvidenceStatus.ListedWithoutEvidence;

    /// <summary>
    /// The skills on record that a text names, each as the text writes it. <see cref="FindEvidence"/> takes any of them.
    /// Set <paramref name="ignoreCase"/> for chat questions where visitors often write skill names in lowercase.
    /// </summary>
    public IReadOnlyList<string> SkillsNamedIn(string text, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        return MatchSkills(text, ignoreCase).Select(m => m.Term).ToList();
    }

    /// <summary>Whether <paramref name="text"/> names <paramref name="skill"/>, respecting its <see cref="Skill.MatchCase"/> list.</summary>
    internal static bool MentionsSkill(string text, Skill skill) =>
        TermsOf(skill, ignoreCase: false).Any(entry => TermMatcher.ContainsTerm(text, entry.Term, entry.MatchCase));

    /// <summary>The skills that a text names, in file order, each with its longest term in the text.</summary>
    private List<(Skill Skill, string Term)> MatchSkills(string text, bool ignoreCase = false) =>
        PlacesIn(text, ignoreCase)
            .GroupBy(place => place.Skill)
            .Select(group => (Skill: group.Key, Longest: group.MaxBy(place => place.Length)))
            .Select(x => (x.Skill, text.Substring(x.Longest.Start, x.Longest.Length)))
            .ToList();

    /// <summary>
    /// Every place in a text that names a skill. A longer name wins over a shorter one inside it, so "Azure SQL" matches the
    /// Azure SQL skill, not also SQL Server's "sql" alias or "azure".
    /// </summary>
    private List<(Skill Skill, int Start, int Length)> PlacesIn(string text, bool ignoreCase = false)
    {
        var places = _knowledge.Skills
            .SelectMany(skill => TermsOf(skill, ignoreCase)
                .SelectMany(entry => TermMatcher.IndexesOfTerm(text, entry.Term, entry.MatchCase)
                    .Select(start => (Skill: skill, Start: start, entry.Term.Length))))
            .Distinct()
            .ToList();

        return places
            .Where(place => !places.Exists(other =>
                other.Length > place.Length
                && other.Start <= place.Start
                && place.Start + place.Length <= other.Start + other.Length))
            .ToList();
    }

    private static IEnumerable<(string Term, bool MatchCase)> TermsOf(Skill skill, bool ignoreCase)
    {
        if (ignoreCase)
        {
            return skill.Names
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => (name.Trim(), MatchCase: false));
        }

        var caseSensitive = skill.MatchCase
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .ToList();
        if (caseSensitive.Count == 0)
        {
            return skill.Names
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => (name.Trim(), MatchCase: false));
        }

        var caseSet = caseSensitive.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var insensitive = skill.Aliases
            .Prepend(skill.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Where(name => !caseSet.Contains(name))
            .Select(name => (Term: name, MatchCase: false));

        return insensitive.Concat(caseSensitive.Select(name => (Term: name, MatchCase: true)));
    }

    /// <summary>
    /// Checks a question before the bot answers it, and returns the approved FAQ answers and declined topics whose
    /// keywords it contains. These are candidates, not verdicts: a keyword can match a word used in another sense
    /// ("health" in "health checks"), so the caller confirms that a candidate is really what was asked before giving its
    /// reply. Approved answers come first, because they were approved word for word even when they touch a declined
    /// topic: an approved answer about working hours may mention family, and a question about it gets that answer, not
    /// the "Personal life" decline. No candidates means the bot answers from the record.
    /// </summary>
    /// <remarks>
    /// Keywords match whole words and phrases with <see cref="TermMatcher"/>, the same way skills match, so "rate" doesn't
    /// catch "error rate" and "pay" doesn't catch "payments". An FAQ entry also matches its own question, without its
    /// trailing punctuation. Within each kind, the entry with the longest matched keyword comes first, then file order.
    /// </remarks>
    public QuestionCheck CheckQuestion(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var text = question.Trim();
        if (text.Length == 0)
        {
            return new QuestionCheck(text, []);
        }

        // A trigger settles the answer, so it is the only candidate.
        if (MatchTrigger(text) is { } hit)
        {
            return new QuestionCheck(text, [new QuestionCandidate(
                QuestionCandidateKind.ApprovedAnswer, hit.Trigger, hit.Entry.Answer.Trim(), hit.Entry.Question, null, Triggered: true)]);
        }

        var approved = Matches(_knowledge.Faq, entry => entry.Keywords.Append(entry.Question.Trim().TrimEnd('?', '.', '!')), text)
            .Select(m => new QuestionCandidate(
                QuestionCandidateKind.ApprovedAnswer, m.Keyword, m.Entry.Answer.Trim(), m.Entry.Question, null));
        var declined = Matches(_knowledge.Policy.DeclinedTopics, topic => topic.Keywords, text)
            .Select(m => new QuestionCandidate(
                QuestionCandidateKind.DeclinedTopic, m.Keyword, m.Entry.Response.Trim(), null, m.Entry.Topic));

        return new QuestionCheck(text, approved.Concat(declined).ToList());
    }

    /// <summary>Entries with a keyword in the text as a whole term, by their longest matched keyword, then in order.</summary>
    private static IEnumerable<(T Entry, string Keyword)> Matches<T>(IEnumerable<T> entries, Func<T, IEnumerable<string>> keywords, string text) =>
        entries
            .Select((entry, order) => (
                Entry: entry,
                Order: order,
                Keyword: keywords(entry)
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Select(k => k.Trim())
                    .Where(k => TermMatcher.ContainsTerm(text, k))
                    .MaxBy(k => k.Length)))
            .Where(x => x.Keyword is not null)
            .OrderByDescending(x => x.Keyword!.Length)
            .ThenBy(x => x.Order)
            .Select(x => (x.Entry, x.Keyword!));

    /// <summary>
    /// Projects that show the given skills: those showing the most of them first, then the closest when
    /// <paramref name="closeness"/> says how close each one is, then ongoing work, then the most recently finished, with undated
    /// projects last.
    /// </summary>
    private List<(Project Project, List<Skill> Skills)> RankProjects(
        IReadOnlyCollection<Skill> skills, IReadOnlyDictionary<string, double>? closeness = null) =>
        skills
            .SelectMany(s => s.EvidenceProjectIds.Distinct(StringComparer.Ordinal).Select(id => (Id: id, Skill: s)))
            .Where(x => _projectsById.ContainsKey(x.Id))
            .GroupBy(x => x.Id, x => x.Skill, StringComparer.Ordinal)
            .Select(group => (Project: _projectsById[group.Key], Skills: group.ToList()))
            .OrderByDescending(x => x.Skills.Count)
            .ThenByDescending(x => closeness?.GetValueOrDefault(x.Project.Id) ?? 0)
            .ThenByDescending(x => x.Project.Start is not null && x.Project.End is null)
            .ThenByDescending(x => x.Project.End ?? x.Project.Start)
            .ThenByDescending(x => x.Project.Start)
            .ToList();

    /// <summary>
    /// Finds a project the same way as <see cref="GetProject"/> and adds the role it sits under, so a reader sees the
    /// role's own period next to the project's dates. A role's end isn't always leaving the employer: a later role there may follow.
    /// </summary>
    public ProjectDetail? GetProjectDetail(string idOrTitle)
    {
        var project = GetProject(idOrTitle);
        if (project is null)
        {
            return null;
        }

        var role = _rolesById.TryGetValue(project.RoleId, out var r)
            ? new ProjectRole(r.Employer, r.Title, FormatPeriod(r.Start, r.End))
            : null;
        return new ProjectDetail(project.Id, project.Title, project.RoleId, project.Start, project.End, project.Skills, project.Summary, project.Story, role);
    }

    private ProjectSummary Summarize(Project project)
    {
        var employer = _rolesById.TryGetValue(project.RoleId, out var role) ? role.Employer : project.RoleId;
        return new ProjectSummary(project.Id, project.Title, employer, PeriodOf(project), project.Summary);
    }

    private static string? PeriodOf(Project project) =>
        project.Start is { } start ? FormatPeriod(start, project.End) : null;

    /// <summary>Lowercase runs of letters and digits, so punctuation and hyphens separate words.</summary>
    private static List<string> Words(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Select(m => m.Value)
            .ToList();

    private static string FormatPeriod(MonthYear start, MonthYear? end) =>
        end is { } finish ? $"{start} to {finish}" : $"{start} to present";
}
