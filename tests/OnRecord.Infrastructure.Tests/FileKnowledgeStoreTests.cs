using OnRecord.Domain.Knowledge;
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
        Assert.Equal(new DateOnly(2026, 11, 27), knowledge.Profile.LastUpdated);
        Assert.Equal(["contoso", "fabrikam"], knowledge.Roles.Select(r => r.Id));
        Assert.True(knowledge.Roles[0].IsCurrent);
        Assert.Equal(3, knowledge.Projects.Count);
        Assert.Equal(NarrativeVoice.ThirdPerson, knowledge.Policy.Voice);

        var migration = Assert.Single(knowledge.Projects, p => p.Id == "order-platform-migration");
        Assert.StartsWith("## What", migration.Story);
        Assert.Equal(new MonthYear(2023, 2), migration.Start);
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
    public async Task Rejects_a_project_file_without_front_matter()
    {
        CopyExample();
        await File.WriteAllTextAsync(Path.Combine(_scratch, "projects", "broken.md"), "# No front matter here\n");

        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("broken.md", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_a_missing_folder_clearly()
    {
        var error = await Assert.ThrowsAsync<KnowledgeLoadException>(() => new FileKnowledgeStore(_scratch).LoadAsync());

        Assert.Contains("does not exist", error.Message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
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
