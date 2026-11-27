namespace OnRecord.Domain.Knowledge;

public sealed record ValidationIssue(string Location, string Message)
{
    public override string ToString() => $"{Location}: {Message}";
}

/// <summary>
/// Checks that a knowledge base is complete and internally consistent: every reference points at
/// something that exists, dates run forwards, and required text is present.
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
        var skillNames = knowledge.Skills.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        ValidateRoles(knowledge.Roles, projectIds, issues);
        ValidateProjects(knowledge.Projects, roleIds, skillNames, issues);
        ValidateSkills(knowledge.Skills, projectIds, issues);
        ValidateFaq(knowledge.Faq, issues);
        ValidatePolicy(knowledge.Policy, issues);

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

            foreach (var projectId in role.ProjectIds.Where(id => !projectIds.Contains(id)))
            {
                issues.Add(new($"{at}.projects", $"Project '{projectId}' does not exist."));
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

            foreach (var skill in project.Skills.Where(s => !skillNames.Contains(s)))
            {
                issues.Add(new($"{at}.skills", $"Skill '{skill}' is not listed in skills."));
            }
        }
    }

    private static void ValidateSkills(IReadOnlyList<Skill> skills, HashSet<string> projectIds, List<ValidationIssue> issues)
    {
        ReportDuplicates(issues, "skills", skills.SelectMany(s => s.Names), StringComparer.OrdinalIgnoreCase);

        foreach (var skill in skills)
        {
            var at = $"skills[{skill.Name}]";
            Require(issues, $"{at}.name", skill.Name);
            Require(issues, $"{at}.category", skill.Category);

            foreach (var projectId in skill.EvidenceProjectIds.Where(id => !projectIds.Contains(id)))
            {
                issues.Add(new($"{at}.evidence", $"Project '{projectId}' does not exist."));
            }
        }
    }

    private static void ValidateFaq(IReadOnlyList<FaqEntry> faq, List<ValidationIssue> issues)
    {
        for (var i = 0; i < faq.Count; i++)
        {
            Require(issues, $"faq[{i}].question", faq[i].Question);
            Require(issues, $"faq[{i}].answer", faq[i].Answer);
        }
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
