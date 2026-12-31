namespace OnRecord.Infrastructure.Knowledge;

// Shapes of the YAML files, kept separate from the domain model so the file format can
// evolve without leaking serializer concerns into OnRecord.Domain.
#pragma warning disable CA1812 // Instantiated by YamlDotNet.

internal sealed class ProfileFile
{
    public string? Name { get; set; }
    public string? Headline { get; set; }
    public string? Location { get; set; }
    public string? Summary { get; set; }
    public WorkPreferencesFile? WorkPreferences { get; set; }
    public ContactFile? Contact { get; set; }
    public List<LinkFile>? Links { get; set; }
    public string? LastUpdated { get; set; }
    public PhotoFile? Photo { get; set; }
    public List<string>? Highlights { get; set; }
    public List<string>? CoreSkills { get; set; }
    public string? Language { get; set; }
}

internal sealed class PhotoFile
{
    public string? Path { get; set; }
    public string? Alt { get; set; }
}

internal sealed class WorkPreferencesFile
{
    public List<string>? TargetRoles { get; set; }
    public string? WorkSetup { get; set; }
    public string? Availability { get; set; }
}

internal sealed class ContactFile
{
    public string? Email { get; set; }
    public string? Note { get; set; }
}

internal sealed class LinkFile
{
    public string? Label { get; set; }
    public string? Url { get; set; }
}

internal sealed class ExperienceFile
{
    public List<RoleFile>? Roles { get; set; }
    public List<EducationFile>? Education { get; set; }
}

internal sealed class RoleFile
{
    public string? Id { get; set; }
    public string? Employer { get; set; }
    public string? Title { get; set; }
    public string? Start { get; set; }
    public string? End { get; set; }
    public string? Location { get; set; }
    public string? Summary { get; set; }
    public List<string>? Projects { get; set; }
}

internal sealed class EducationFile
{
    public string? Institution { get; set; }
    public string? Credential { get; set; }
    public int? Year { get; set; }
}

internal sealed class SkillsFile
{
    public List<SkillFile>? Skills { get; set; }
}

internal sealed class SkillFile
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public List<string>? Aliases { get; set; }
    public List<string>? MatchCase { get; set; }
    public List<string>? Evidence { get; set; }
    public string? Note { get; set; }
}

internal sealed class FaqFile
{
    public List<FaqEntryFile>? Faq { get; set; }
}

internal sealed class FaqEntryFile
{
    public string? Question { get; set; }
    public string? Answer { get; set; }
    public List<string>? Keywords { get; set; }
    public List<string>? Triggers { get; set; }
}

internal sealed class PolicyFile
{
    public string? Voice { get; set; }
    public string? UnknownAnswer { get; set; }
    public List<DeclinedTopicFile>? DeclinedTopics { get; set; }
    public List<SmallTalkFile>? SmallTalk { get; set; }
}

internal sealed class SmallTalkFile
{
    public string? Name { get; set; }
    public List<string>? Phrases { get; set; }
    public string? Reply { get; set; }
}

internal sealed class DeclinedTopicFile
{
    public string? Topic { get; set; }
    public List<string>? Keywords { get; set; }
    public string? Response { get; set; }
}

internal sealed class ProjectFrontMatter
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Role { get; set; }
    public string? Start { get; set; }
    public string? End { get; set; }
    public List<string>? Skills { get; set; }
    public string? Summary { get; set; }
}
