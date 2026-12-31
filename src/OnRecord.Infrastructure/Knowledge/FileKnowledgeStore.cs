using System.Globalization;
using OnRecord.Application.Ports;
using OnRecord.Domain.Knowledge;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace OnRecord.Infrastructure.Knowledge;

/// <summary>
/// Reads a knowledge folder: <c>profile.yaml</c>, <c>experience.yaml</c>, <c>skills.yaml</c>,
/// <c>faq.yaml</c>, <c>policy.yaml</c> and one Markdown file per project in <c>projects/</c>.
/// The result is validated before it is returned, so a broken folder fails at startup, not mid-conversation.
/// See docs/knowledge-format.md.
/// </summary>
public sealed class FileKnowledgeStore : IKnowledgeStore
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    private readonly string _root;

    public FileKnowledgeStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _root = rootDirectory;
    }

    public async Task<KnowledgeBase> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_root))
        {
            throw new KnowledgeLoadException($"Knowledge folder '{_root}' does not exist.");
        }

        var profile = await ReadYamlAsync<ProfileFile>("profile.yaml", required: true, cancellationToken);
        var experience = await ReadYamlAsync<ExperienceFile>("experience.yaml", required: true, cancellationToken);
        var skills = await ReadYamlAsync<SkillsFile>("skills.yaml", required: true, cancellationToken);
        var faq = await ReadYamlAsync<FaqFile>("faq.yaml", required: false, cancellationToken);
        var policy = await ReadYamlAsync<PolicyFile>("policy.yaml", required: true, cancellationToken);
        var projects = await ReadProjectsAsync(cancellationToken);

        var knowledge = new KnowledgeBase(
            MapProfile(profile),
            (experience.Roles ?? []).Select(MapRole).ToList(),
            (experience.Education ?? []).Select(e => new Education(e.Institution ?? "", e.Credential ?? "", e.Year)).ToList(),
            projects,
            (skills.Skills ?? []).Select(MapSkill).ToList(),
            (faq.Faq ?? []).Select(f => new FaqEntry(f.Question ?? "", f.Answer?.Trim() ?? "", f.Keywords ?? [], f.Triggers ?? [])).ToList(),
            MapPolicy(policy));

        var issues = KnowledgeValidator.Validate(knowledge).ToList();
        if (knowledge.Profile.Photo is { } photo
            && issues.All(i => i.Location != "profile.photo.path")
            && !File.Exists(Path.Combine(_root, photo.Path)))
        {
            issues.Add(new ValidationIssue("profile.photo.path", $"'{photo.Path}' is not in the knowledge folder."));
        }

        return issues.Count == 0 ? knowledge : throw new KnowledgeLoadException(issues);
    }

    private async Task<T> ReadYamlAsync<T>(string fileName, bool required, CancellationToken cancellationToken)
        where T : new()
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            return required
                ? throw new KnowledgeLoadException($"Required file '{fileName}' is missing from '{_root}'.")
                : new T();
        }

        var text = await File.ReadAllTextAsync(path, cancellationToken);
        return Deserialize<T>(text, fileName) ?? new T();
    }

    private async Task<List<Project>> ReadProjectsAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_root, "projects");
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var projects = new List<Project>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.md").Order(StringComparer.Ordinal))
        {
            var fileName = Path.Combine("projects", Path.GetFileName(path));
            var text = await File.ReadAllTextAsync(path, cancellationToken);
            var (frontMatter, body) = SplitFrontMatter(text, fileName);
            var meta = Deserialize<ProjectFrontMatter>(frontMatter, fileName, lineOffset: 1) ?? new ProjectFrontMatter();

            projects.Add(new Project(
                meta.Id ?? Path.GetFileNameWithoutExtension(path),
                meta.Title ?? "",
                meta.Role ?? "",
                ParseOptionalMonth(meta.Start, $"{fileName} start"),
                ParseOptionalMonth(meta.End, $"{fileName} end"),
                meta.Skills ?? [],
                meta.Summary?.Trim() ?? "",
                WithoutEmptyLines(body)));
        }

        return projects;
    }

    /// <summary>Without the empty lines before the text. An indent of its first line stays, because in Markdown it can mean code.</summary>
    private static string WithoutEmptyLines(string body)
    {
        var before = body[..^body.TrimStart().Length];
        return body[(before.LastIndexOf('\n') + 1)..].TrimEnd();
    }

    private static (string FrontMatter, string Body) SplitFrontMatter(string text, string fileName)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        const string fence = "---\n";
        if (!normalized.StartsWith(fence, StringComparison.Ordinal))
        {
            throw new KnowledgeLoadException($"{fileName}: must start with YAML front matter between '---' lines.");
        }

        var close = normalized.IndexOf("\n---\n", fence.Length - 1, StringComparison.Ordinal);
        if (close >= 0)
        {
            return (normalized[fence.Length..(close + 1)], normalized[(close + 5)..]);
        }

        if (normalized.EndsWith("\n---", StringComparison.Ordinal))
        {
            return (normalized[fence.Length..(normalized.Length - 3)], string.Empty);
        }

        throw new KnowledgeLoadException($"{fileName}: the front matter has no closing '---' line.");
    }

    private static T? Deserialize<T>(string yaml, string fileName, long lineOffset = 0)
    {
        try
        {
            return Yaml.Deserialize<T>(yaml);
        }
        catch (YamlException ex)
        {
            throw new KnowledgeLoadException($"{fileName} (line {ex.Start.Line + lineOffset}): {ex.InnerException?.Message ?? ex.Message}", ex);
        }
    }

    private static Profile MapProfile(ProfileFile file)
    {
        var lastUpdated = DateOnly.TryParseExact(file.LastUpdated, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new KnowledgeLoadException("profile.yaml: lastUpdated must be a date in the form YYYY-MM-DD.");

        return new Profile(
            file.Name ?? "",
            file.Headline ?? "",
            file.Location ?? "",
            file.Summary?.Trim() ?? "",
            new WorkPreferences(
                file.WorkPreferences?.TargetRoles ?? [],
                file.WorkPreferences?.WorkSetup ?? "",
                file.WorkPreferences?.Availability ?? ""),
            new ContactInfo(file.Contact?.Email ?? "", file.Contact?.Note?.Trim()),
            (file.Links ?? []).Select(MapLink).ToList(),
            lastUpdated)
        {
            Photo = file.Photo is null ? null : new ProfilePhoto(file.Photo.Path?.Trim() ?? "", file.Photo.Alt?.Trim() ?? ""),
            Highlights = file.Highlights ?? [],
            CoreSkills = file.CoreSkills ?? [],
            Language = file.Language is null
                ? LanguageTags.Default
                : LanguageTags.TryNormalize(file.Language, out var language) ? language : file.Language.Trim(),
        };
    }

    private static ProfileLink MapLink(LinkFile link) =>
        Uri.TryCreate(link.Url, UriKind.Absolute, out var url) && url.Scheme is "https" or "http"
            ? new ProfileLink(link.Label ?? url.Host, url)
            : throw new KnowledgeLoadException($"profile.yaml: link '{link.Label}' needs an absolute http(s) URL.");

    private static Role MapRole(RoleFile role) =>
        new(
            role.Id ?? "",
            role.Employer ?? "",
            role.Title ?? "",
            ParseOptionalMonth(role.Start, $"experience.yaml role '{role.Id}' start")
                ?? throw new KnowledgeLoadException($"experience.yaml: role '{role.Id}' needs a start date (YYYY-MM)."),
            ParseOptionalMonth(role.End, $"experience.yaml role '{role.Id}' end"),
            role.Location,
            role.Summary?.Trim() ?? "",
            role.Projects ?? []);

    private static Skill MapSkill(SkillFile skill) =>
        new(skill.Name ?? "", skill.Category ?? "", skill.Aliases ?? [], skill.Evidence ?? [], skill.Note?.Trim())
        {
            MatchCase = skill.MatchCase ?? [],
        };

    private static DisclosurePolicy MapPolicy(PolicyFile policy)
    {
        var voice = policy.Voice?.Trim().ToLowerInvariant() switch
        {
            null or "" or "third-person" => NarrativeVoice.ThirdPerson,
            "first-person" => NarrativeVoice.FirstPerson,
            var other => throw new KnowledgeLoadException($"policy.yaml: voice '{other}' must be 'third-person' or 'first-person'."),
        };

        return new DisclosurePolicy(
            voice,
            policy.UnknownAnswer?.Trim() ?? "",
            (policy.DeclinedTopics ?? [])
                .Select(t => new DeclinedTopic(t.Topic ?? "", t.Keywords ?? [], t.Response?.Trim() ?? ""))
                .ToList())
        {
            SmallTalk = (policy.SmallTalk ?? [])
                .Select(s => new SmallTalkReply(s.Name ?? "", s.Phrases ?? [], s.Reply?.Trim() ?? ""))
                .ToList(),
        };
    }

    private static MonthYear? ParseOptionalMonth(string? value, string location)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return MonthYear.TryParse(value, out var month)
            ? month
            : throw new KnowledgeLoadException($"{location}: '{value}' must be a year and month in the form YYYY-MM.");
    }
}
