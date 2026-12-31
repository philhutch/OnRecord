namespace OnRecord.Domain.Knowledge;

public sealed record ValidationIssue(string Location, string Message)
{
    public override string ToString() => $"{Location}: {Message}";
}

/// <summary>
/// Checks that a knowledge base is complete and internally consistent: every reference points at
/// something that exists and points back, dates run forwards, and required text is present.
/// </summary>
public static class KnowledgeValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(KnowledgeBase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);

        var issues = new List<ValidationIssue>();
        ValidateProfile(knowledge.Profile, issues);

        var projectIds = knowledge.Projects.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var roleIds = knowledge.Roles.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var skillNames = knowledge.Skills.Select(s => s.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        ValidateRoles(knowledge.Roles, projectIds, issues);
        ValidateEducation(knowledge.Education, issues);
        ValidateProjects(knowledge.Projects, roleIds, skillNames, issues);
        ValidateSkills(knowledge.Skills, projectIds, issues);
        ValidateRoleLinks(knowledge.Roles, knowledge.Projects, issues);
        ValidateSkillLinks(knowledge.Skills, knowledge.Projects, issues);
        ValidateFaq(knowledge.Faq, issues);
        ValidatePolicy(knowledge.Policy, issues);
        ValidateOverview(knowledge.Profile, projectIds, knowledge.Skills, issues);

        return issues;
    }

    private static void ValidateProfile(Profile profile, List<ValidationIssue> issues)
    {
        Require(issues, "profile.name", profile.Name);
        Require(issues, "profile.headline", profile.Headline);
        Require(issues, "profile.location", profile.Location);
        Require(issues, "profile.summary", profile.Summary);
        Require(issues, "profile.workPreferences.workSetup", profile.WorkPreferences.WorkSetup);
        Require(issues, "profile.workPreferences.availability", profile.WorkPreferences.Availability);

        var email = profile.Contact.Email;
        if (string.IsNullOrWhiteSpace(email) || email.Count(c => c == '@') != 1 || email.StartsWith('@') || email.EndsWith('@'))
        {
            issues.Add(new("profile.contact.email", "A valid email address is required."));
        }

        if (!LanguageTags.TryNormalize(profile.Language, out _))
        {
            issues.Add(new("profile.language", $"'{profile.Language}' is not a supported language tag (for example 'en', 'fr', 'fr-CA', 'zh-Hans')."));
        }
    }

    private static void ValidateRoles(IReadOnlyList<Role> roles, HashSet<string> projectIds, List<ValidationIssue> issues)
    {
        ReportDuplicates(issues, "roles", roles.Select(r => r.Id), StringComparer.Ordinal);

        foreach (var role in roles)
        {
            var at = $"roles[{role.Id}]";
            Require(issues, $"{at}.id", role.Id);
            Require(issues, $"{at}.employer", role.Employer);
            Require(issues, $"{at}.title", role.Title);
            Require(issues, $"{at}.summary", role.Summary);
            CheckDateOrder(issues, at, role.Start, role.End);
            ReportDuplicates(issues, $"{at}.projects", role.ProjectIds, StringComparer.Ordinal);

            foreach (var projectId in role.ProjectIds.Where(id => !projectIds.Contains(id)))
            {
                issues.Add(new($"{at}.projects", $"Project '{projectId}' does not exist."));
            }
        }
    }

    private static void ValidateEducation(IReadOnlyList<Education> education, List<ValidationIssue> issues)
    {
        for (var i = 0; i < education.Count; i++)
        {
            Require(issues, $"education[{i}].institution", education[i].Institution);
            Require(issues, $"education[{i}].credential", education[i].Credential);
            if (education[i].Year is { } year and (< 1900 or > 9999))
            {
                issues.Add(new($"education[{i}].year", $"Year {year} is not a four-digit year."));
            }
        }
    }

    private static void ValidateProjects(
        IReadOnlyList<Project> projects,
        HashSet<string> roleIds,
        HashSet<string> skillNames,
        List<ValidationIssue> issues)
    {
        ReportDuplicates(issues, "projects", projects.Select(p => p.Id), StringComparer.Ordinal);

        foreach (var project in projects)
        {
            var at = $"projects[{project.Id}]";
            Require(issues, $"{at}.id", project.Id);
            Require(issues, $"{at}.title", project.Title);
            Require(issues, $"{at}.summary", project.Summary);
            Require(issues, $"{at}.story", project.Story);

            if (!roleIds.Contains(project.RoleId))
            {
                issues.Add(new($"{at}.role", $"Role '{project.RoleId}' does not exist."));
            }

            if (project.Start is { } start)
            {
                CheckDateOrder(issues, at, start, project.End);
            }
            else if (project.End is not null)
            {
                issues.Add(new($"{at}.start", "A project with an end date needs a start date."));
            }

            ReportDuplicates(issues, $"{at}.skills", project.Skills.Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var skill in project.Skills.Where(s => !skillNames.Contains(s.Trim())))
            {
                issues.Add(new($"{at}.skills", $"Skill '{skill}' is not listed in skills."));
            }
        }
    }

    private static void ValidateSkills(IReadOnlyList<Skill> skills, HashSet<string> projectIds, List<ValidationIssue> issues)
    {
        ReportDuplicates(
            issues,
            "skills",
            skills.SelectMany(s => s.Names).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
            StringComparer.OrdinalIgnoreCase);

        foreach (var skill in skills)
        {
            var at = $"skills[{skill.Name}]";
            Require(issues, $"{at}.name", skill.Name);
            Require(issues, $"{at}.category", skill.Category);
            RequireEach(issues, $"{at}.aliases", skill.Aliases);
            RequireEach(issues, $"{at}.matchCase", skill.MatchCase);
            ReportDuplicates(
                issues,
                $"{at}.matchCase",
                skill.MatchCase.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()),
                StringComparer.OrdinalIgnoreCase);
            ReportDuplicates(issues, $"{at}.evidence", skill.EvidenceProjectIds, StringComparer.Ordinal);

            foreach (var projectId in skill.EvidenceProjectIds.Where(id => !projectIds.Contains(id)))
            {
                issues.Add(new($"{at}.evidence", $"Project '{projectId}' does not exist."));
            }
        }
    }

    /// <summary>Each project sits under exactly one role: the one its <c>role</c> field names.</summary>
    private static void ValidateRoleLinks(IReadOnlyList<Role> roles, IReadOnlyList<Project> projects, List<ValidationIssue> issues)
    {
        var rolesById = roles.GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var projectsById = projects.GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var role in roles)
        {
            foreach (var project in role.ProjectIds.Distinct(StringComparer.Ordinal).Where(projectsById.ContainsKey).Select(id => projectsById[id]))
            {
                if (!string.Equals(project.RoleId, role.Id, StringComparison.Ordinal))
                {
                    issues.Add(new($"roles[{role.Id}].projects", $"Project '{project.Id}' belongs to role '{project.RoleId}', not '{role.Id}'."));
                }
            }
        }

        foreach (var project in projectsById.Values)
        {
            if (rolesById.TryGetValue(project.RoleId, out var role) && !role.ProjectIds.Contains(project.Id, StringComparer.Ordinal))
            {
                issues.Add(new($"projects[{project.Id}].role", $"Role '{role.Id}' does not list this project under its projects."));
            }
        }
    }

    /// <summary>A skill's evidence and the projects' own skill lists must agree, both ways.</summary>
    private static void ValidateSkillLinks(IReadOnlyList<Skill> skills, IReadOnlyList<Project> projects, List<ValidationIssue> issues)
    {
        var projectsById = projects.GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var skill in skills)
        {
            foreach (var project in skill.EvidenceProjectIds.Distinct(StringComparer.Ordinal).Where(projectsById.ContainsKey).Select(id => projectsById[id]))
            {
                if (!project.Skills.Any(s => string.Equals(s.Trim(), skill.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    issues.Add(new($"skills[{skill.Name}].evidence", $"Project '{project.Id}' does not list '{skill.Name}' in its skills."));
                }
            }
        }

        var skillsByName = skills
            .GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var project in projectsById.Values)
        {
            foreach (var name in project.Skills.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (skillsByName.TryGetValue(name, out var skill) && !skill.EvidenceProjectIds.Contains(project.Id, StringComparer.Ordinal))
                {
                    issues.Add(new($"projects[{project.Id}].skills", $"Skill '{skill.Name}' does not list this project under its evidence."));
                }
            }
        }
    }

    private static void ValidateFaq(IReadOnlyList<FaqEntry> faq, List<ValidationIssue> issues)
    {
        for (var i = 0; i < faq.Count; i++)
        {
            Require(issues, $"faq[{i}].question", faq[i].Question);
            Require(issues, $"faq[{i}].answer", faq[i].Answer);
            RequireEach(issues, $"faq[{i}].keywords", faq[i].Keywords);
            RequireEach(issues, $"faq[{i}].triggers", faq[i].Triggers);
        }

        // The same trigger on two entries would make the answer depend on file order.
        ReportDuplicates(
            issues,
            "faq triggers",
            faq.SelectMany(f => f.Triggers.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void ValidatePolicy(DisclosurePolicy policy, List<ValidationIssue> issues)
    {
        Require(issues, "policy.unknownAnswer", policy.UnknownAnswer);

        foreach (var topic in policy.DeclinedTopics)
        {
            var at = $"policy.declinedTopics[{topic.Topic}]";
            Require(issues, $"{at}.topic", topic.Topic);
            Require(issues, $"{at}.response", topic.Response);
            if (topic.Keywords.Count == 0)
            {
                issues.Add(new($"{at}.keywords", "At least one keyword is required."));
            }

            RequireEach(issues, $"{at}.keywords", topic.Keywords);
        }

        ValidateSmallTalk(policy.SmallTalk, issues);
    }

    private static void ValidateSmallTalk(IReadOnlyList<SmallTalkReply> replies, List<ValidationIssue> issues)
    {
        ReportDuplicates(issues, "policy.smallTalk", replies.Select(r => r.Name.Trim()), StringComparer.OrdinalIgnoreCase);

        foreach (var reply in replies)
        {
            var at = $"policy.smallTalk[{reply.Name}]";
            Require(issues, $"{at}.name", reply.Name);
            Require(issues, $"{at}.reply", reply.Reply);
            if (reply.Phrases.Count == 0)
            {
                issues.Add(new($"{at}.phrases", "At least one phrase is required."));
            }

            // A phrase of only punctuation ("?!") would match an empty message, so it counts as blank.
            if (reply.Phrases.Any(p => p is null || SmallTalkReply.NormalizePhrase(p).Length == 0))
            {
                issues.Add(new($"{at}.phrases", "Each phrase needs at least one letter or digit."));
            }
        }

        // The same phrase under two replies would make the reply depend on file order.
        ReportDuplicates(
            issues,
            "policy.smallTalk phrases",
            replies.SelectMany(r => r.Phrases.OfType<string>().Select(SmallTalkReply.NormalizePhrase).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal)),
            StringComparer.Ordinal);
    }

    private static void ValidateOverview(Profile profile, HashSet<string> projectIds, IReadOnlyList<Skill> skills, List<ValidationIssue> issues)
    {
        if (profile.Photo is { } photo)
        {
            Require(issues, "profile.photo.alt", photo.Alt);
            if (!IsSafeRelativeImagePath(photo.Path))
            {
                issues.Add(new("profile.photo.path", $"'{photo.Path}' must be a .jpg, .jpeg, .png or .webp file inside the knowledge folder, written as a relative path."));
            }
        }

        RequireEach(issues, "profile.highlights", profile.Highlights);
        RequireEach(issues, "profile.coreSkills", profile.CoreSkills);
        var highlights = profile.Highlights.Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        var coreSkills = profile.CoreSkills.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();

        ReportDuplicates(issues, "profile.highlights", highlights, StringComparer.Ordinal);
        foreach (var id in highlights.Where(id => !projectIds.Contains(id)))
        {
            issues.Add(new("profile.highlights", $"Project '{id}' does not exist."));
        }

        var skillNames = skills.Select(s => s.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ReportDuplicates(issues, "profile.coreSkills", coreSkills, StringComparer.OrdinalIgnoreCase);
        foreach (var name in coreSkills.Where(n => !skillNames.Contains(n)))
        {
            issues.Add(new("profile.coreSkills", $"Skill '{name}' is not listed in skills (use the skill's name, not an alias)."));
        }
    }

    private static bool IsSafeRelativeImagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\', StringComparison.Ordinal) || path.Contains(':', StringComparison.Ordinal)
            || path.StartsWith('/'))
        {
            return false;
        }

        var segments = path.Split('/');
        if (segments.Any(s => s.Length == 0 || s is "." or ".." || s.StartsWith('.')))
        {
            return false;
        }

        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return extension is ".jpg" or ".jpeg" or ".png" or ".webp";
    }

    private static void RequireEach(List<ValidationIssue> issues, string location, IReadOnlyList<string> values)
    {
        if (values.Any(string.IsNullOrWhiteSpace))
        {
            issues.Add(new(location, "Blank entries are not allowed."));
        }
    }

    private static void Require(List<ValidationIssue> issues, string location, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            issues.Add(new(location, "A value is required."));
        }
    }

    private static void CheckDateOrder(List<ValidationIssue> issues, string location, MonthYear start, MonthYear? end)
    {
        if (end is { } finish && finish < start)
        {
            issues.Add(new($"{location}.end", $"End {finish} is before start {start}."));
        }
    }

    private static void ReportDuplicates(
        List<ValidationIssue> issues,
        string location,
        IEnumerable<string> keys,
        StringComparer comparer)
    {
        foreach (var duplicate in keys.GroupBy(k => k, comparer).Where(g => g.Count() > 1))
        {
            issues.Add(new(location, $"'{duplicate.Key}' appears more than once."));
        }
    }
}
