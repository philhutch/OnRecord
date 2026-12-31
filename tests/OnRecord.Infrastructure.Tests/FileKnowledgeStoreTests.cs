using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.Infrastructure.Tests;

public sealed class FileKnowledgeStoreTests : IDisposable
{
    private static readonly string Example = Path.Combine(AppContext.BaseDirectory, "examples", "jordan-sample");
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "onrecord-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Loads_the_example_person_without_validation_issues()
    {
        var knowledge = await new FileKnowledgeStore(Example).LoadAsync();

        Assert.Equal("Jordan Sample", knowledge.Profile.Name);
        Assert.Equal("en", knowledge.Profile.Language);
        Assert.Equal(new DateOnly(2026, 11, 27), knowledge.Profile.LastUpdated);
        Assert.Equal(["contoso", "fabrikam"], knowledge.Roles.Select(r => r.Id));
        Assert.True(knowledge.Roles[0].IsCurrent);
        Assert.Equal(3, knowledge.Projects.Count);
        Assert.Equal(NarrativeVoice.ThirdPerson, knowledge.Policy.Voice);

        var migration = Assert.Single(knowledge.Projects, p => p.Id == "order-platform-migration");
        Assert.StartsWith("## What", migration.Story);
        Assert.Equal(new MonthYear(2023, 2), migration.Start);

        Assert.Equal(["order-platform-migration", "tenant-authorization"], knowledge.Profile.Highlights);
        Assert.Equal(["greeting", "thanks", "goodbye"], knowledge.Policy.SmallTalk.Select(r => r.Name));
        Assert.Contains("hi", knowledge.Policy.SmallTalk[0].Phrases);
        Assert.Equal(["ramblers"], Assert.Single(knowledge.Faq, f => f.Triggers.Count > 0).Triggers);
        Assert.Equal("images/jordan-placeholder.png", knowledge.Profile.Photo?.Path);

        var rest = Assert.Single(knowledge.Skills, s => s.Name == "REST APIs");
        Assert.Equal(["rest api", "restful"], rest.Aliases);
        Assert.Equal(["REST"], rest.MatchCase);
    }

    [Fact]
    public async Task Loads_a_photo_that_is_in_the_folder()
    {
        CopyExample();
        Directory.CreateDirectory(Path.Combine(_scratch, "images"));
        await File.WriteAllBytesAsync(Path.Combine(_scratch, "images", "jordan.png"), [0x89, 0x50, 0x4E, 0x47]);
        await ReplaceInProfileAsync("images/jordan-placeholder.png", "images/jordan.png");

        var knowledge = await new FileKnowledgeStore(_scratch).LoadAsync();

        Assert.Equal("images/jordan.png", knowledge.Profile.Photo?.Path);
    }

    [Fact]
    public async Task Reports_a_photo_that_is_missing()
    {
        CopyExample();
        await ReplaceInProfileAsync("images/jordan-placeholder.png", "jordan.jpg");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        var issue = Assert.Single(error.Issues);
        Assert.Equal("profile.photo.path", issue.Location);
    }

    [Fact]
    public async Task Fails_with_the_validation_issues_when_a_reference_is_broken()
    {
        CopyExample();
        var path = Path.Combine(_scratch, "experience.yaml");
        await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("- reporting-api", "- no-such-project", StringComparison.Ordinal));

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains(error.Issues, i => i.Message.Contains("no-such-project", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rejects_unknown_fields_so_typos_are_caught()
    {
        CopyExample();
        await File.AppendAllTextAsync(Path.Combine(_scratch, "profile.yaml"), "\nnickname: JS\n");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.StartsWith("profile.yaml", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rejects_duplicate_yaml_keys_with_file_and_line()
    {
        CopyExample();
        var path = Path.Combine(_scratch, "profile.yaml");
        var existing = await File.ReadAllTextAsync(path);
        var normalized = existing.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        var duplicateLine = normalized.Count(c => c == '\n') + 2;
        await File.WriteAllTextAsync(path, normalized + "\nname: Duplicate Person\n");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.StartsWith($"profile.yaml (line {duplicateLine}):", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rejects_a_project_file_without_front_matter()
    {
        CopyExample();
        await File.WriteAllTextAsync(Path.Combine(_scratch, "projects", "broken.md"), "# No front matter here\n");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("broken.md", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Parses_project_front_matter_ending_at_eof_and_reports_missing_story(string newline)
    {
        CopyExample();
        var path = Path.Combine(_scratch, "projects", "reporting-api.md");
        var normalized = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var close = normalized.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        var frontMatterOnly = normalized[..(close + 4)].Replace("\n", newline, StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, frontMatterOnly);

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        var issue = Assert.Single(error.Issues);
        Assert.Equal("projects[reporting-api].story", issue.Location);
    }

    [Fact]
    public async Task Rejects_a_project_file_with_non_closing_fence_at_eof()
    {
        CopyExample();
        var path = Path.Combine(_scratch, "projects", "reporting-api.md");
        await File.WriteAllTextAsync(path, "---\nid: reporting-api\n---extra");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("no closing '---' line", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_project_front_matter_yaml_errors_with_actual_file_line_numbers()
    {
        CopyExample();
        var projectWithUnknownField = string.Join("\n", [
            "---",
            "id: reporting-api",
            "title: Self-service reporting API",
            "unknownField: oops",
            "---",
            "Story body.",
        ]);
        await File.WriteAllTextAsync(Path.Combine(_scratch, "projects", "reporting-api.md"), projectWithUnknownField);

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("reporting-api.md (line 4):", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_project_front_matter_duplicate_keys_with_actual_file_line_numbers()
    {
        CopyExample();
        var projectWithDuplicateKey = string.Join("\n", [
            "---",
            "id: reporting-api",
            "title: Self-service reporting API",
            "title: Duplicate title",
            "---",
            "Story body.",
        ]);
        await File.WriteAllTextAsync(Path.Combine(_scratch, "projects", "reporting-api.md"), projectWithDuplicateKey);

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("reporting-api.md (line 4):", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_a_missing_folder_clearly()
    {
        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("does not exist", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\n\n    code();\n\nReleased it.\n\n", "    code();\n\nReleased it.")]
    [InlineData("  \n\r\n\tcode();\r\n\r\nReleased it.", "\tcode();\n\nReleased it.")]
    [InlineData("Released it.\n", "Released it.")]
    public async Task Keeps_the_indent_of_the_first_line_of_a_story(string body, string expected)
    {
        await ReplaceStoryAsync(body);

        var knowledge = await new FileKnowledgeStore(_scratch).LoadAsync();

        Assert.Equal(expected, Assert.Single(knowledge.Projects, p => p.Id == "reporting-api").Story);
    }

    [Theory]
    [InlineData("    Console.WriteLine(\"first\");\n\nDocumented the release procedure.")]
    [InlineData("- ```csharp\n  Console.WriteLine(\"fenced\");\n  ```\n\nDocumented the release procedure.")]
    [InlineData("-     Console.WriteLine(\"item\");\n\nDocumented the release procedure.")]
    public async Task Code_in_a_project_file_is_no_sentence_of_the_record(string body)
    {
        await ReplaceStoryAsync(body);
        var knowledge = await new FileKnowledgeStore(_scratch).LoadAsync();

        var error = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            shows:
              C#: [Console.WriteLine, Documented the release procedure.]
            """, knowledge));

        Assert.Equal(["shows 'C#': no sentence on record starts with 'Console.WriteLine'."], error.Issues.Where(i => i.StartsWith("shows", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Rejects_an_unsupported_profile_language()
    {
        CopyExample();
        await ReplaceInProfileAsync("language: en", "language: pirate");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        var issue = Assert.Single(error.Issues);
        Assert.Equal("profile.language", issue.Location);
    }

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    private async Task ReplaceStoryAsync(string body)
    {
        CopyExample();
        var path = Path.Combine(_scratch, "projects", "reporting-api.md");
        var text = (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n");
        await File.WriteAllTextAsync(path, text[..(text.IndexOf("\n---\n", 3, StringComparison.Ordinal) + 5)] + body);
    }

    private async Task ReplaceInProfileAsync(string oldValue, string newValue)
    {
        var path = Path.Combine(_scratch, "profile.yaml");
        await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace(oldValue, newValue, StringComparison.Ordinal));
    }

    private void CopyExample()
    {
        foreach (var file in Directory.EnumerateFiles(Example, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_scratch, Path.GetRelativePath(Example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
