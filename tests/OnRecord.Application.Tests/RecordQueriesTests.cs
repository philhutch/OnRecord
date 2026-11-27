using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

public class RecordQueriesTests
{
    private readonly RecordQueries _queries = new(Knowledge());

    [Fact]
    public void ListExperience_puts_the_current_role_first()
    {
        var roles = _queries.ListExperience();

        Assert.Equal(["contoso", "fabrikam"], roles.Select(r => r.RoleId));
        Assert.Equal("2018-04 to present", roles[0].Period);
        Assert.Equal(["platform", "migration"], roles[0].Projects.Select(p => p.Id));
    }

    [Fact]
    public void GetProject_finds_by_id_or_title_words()
    {
        Assert.Equal("migration", _queries.GetProject("migration")?.Id);
        Assert.Equal("reports", _queries.GetProject("reporting")?.Id);
        Assert.Null(_queries.GetProject("blockchain"));
    }

    [Fact]
    public void FindEvidence_resolves_aliases_and_lists_ongoing_work_first_then_newest()
    {
        var evidence = _queries.FindEvidence("csharp");

        Assert.Equal(EvidenceStatus.Evidenced, evidence.Status);
        Assert.Equal("C#", evidence.Skill?.Name);
        Assert.Equal(["platform", "migration", "reports"], evidence.Projects.Select(p => p.Id));
        Assert.Equal("2024-01 to present", evidence.Projects[0].Period);
    }

    [Fact]
    public void FindEvidence_separates_listed_skills_from_unknown_ones()
    {
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, _queries.FindEvidence("Kubernetes").Status);
        Assert.Equal(EvidenceStatus.NotOnRecord, _queries.FindEvidence("Rust").Status);
    }

    [Fact]
    public void MatchRequirements_pairs_each_requirement_with_evidence_or_says_there_is_none()
    {
        var matches = _queries.MatchRequirements(
        [
            "5+ years building APIs in C#",
            "Experience running Kubernetes in production",
            "Go or Rust",
            "  ",
        ]);

        Assert.Equal(3, matches.Count);
        Assert.Equal(EvidenceStatus.Evidenced, matches[0].Status);
        Assert.Equal("C#", Assert.Single(matches[0].MatchedSkills).Name);
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, matches[1].Status);
        Assert.Equal("No project on record.", Assert.Single(matches[1].MatchedSkills).Note);
        Assert.Equal(EvidenceStatus.NotOnRecord, matches[2].Status);
        Assert.Empty(matches[2].Projects);
    }

    [Fact]
    public void MatchRequirements_prefers_a_longer_skill_name_over_a_shorter_one_inside_it()
    {
        var match = Assert.Single(_queries.MatchRequirements(["Azure SQL"]));

        var skill = Assert.Single(match.MatchedSkills);
        Assert.Equal("Azure SQL", skill.Name);
        Assert.Equal("Azure SQL", skill.MatchedTerm);
    }

    [Fact]
    public void MatchRequirements_says_which_term_matched_and_passes_on_the_skill_note()
    {
        var match = Assert.Single(_queries.MatchRequirements(["Azure Cosmos DB"]));

        var skill = Assert.Single(match.MatchedSkills);
        Assert.Equal("Microsoft Azure", skill.Name);
        Assert.Equal("Azure", skill.MatchedTerm);
        Assert.Equal("App Service and Azure SQL only.", skill.Note);
    }

    [Fact]
    public void MatchRequirements_ranks_projects_showing_more_of_the_matched_skills_first()
    {
        var match = Assert.Single(_queries.MatchRequirements(["C# with SQL Server"]));

        Assert.Equal(["C#", "SQL Server"], match.MatchedSkills.Select(s => s.Name));
        Assert.Equal(["reports", "platform", "migration"], match.Projects.Select(p => p.Id));
    }

    private static KnowledgeBase Knowledge() => new(
        new Profile(
            "Jordan Sample",
            "Senior Backend Developer",
            "Seattle, WA",
            "Builds things.",
            new WorkPreferences([], "Hybrid", "Two weeks"),
            new ContactInfo("jordan@example.com", null),
            [],
            new DateOnly(2026, 11, 27)),
        [
            new Role("fabrikam", "Fabrikam, Inc.", "Developer", new MonthYear(2015, 6), new MonthYear(2018, 3), null, "Reports.", ["reports"]),
            new Role("contoso", "Contoso Ltd.", "Senior Developer", new MonthYear(2018, 4), null, null, "Platform.", ["platform", "migration"]),
        ],
        [],
        [
            new Project("reports", "Reporting API", "fabrikam", new MonthYear(2016, 5), new MonthYear(2017, 2), ["C#", "SQL Server"], "Reports.", "Story."),
            new Project("migration", "Order platform migration", "contoso", new MonthYear(2023, 2), new MonthYear(2023, 8), ["C#", "Azure SQL", "Microsoft Azure"], "Moved.", "Story."),
            new Project("platform", "Tenant platform", "contoso", new MonthYear(2024, 1), null, ["C#", "Microsoft Azure"], "Ongoing.", "Story."),
        ],
        [
            new Skill("C#", "Languages", ["csharp"], ["reports", "migration", "platform"], null),
            new Skill("Azure SQL", "Data", [], ["migration"], null),
            new Skill("SQL Server", "Data", ["sql", "t-sql"], ["reports"], null),
            new Skill("Microsoft Azure", "Cloud", ["azure"], ["migration", "platform"], "App Service and Azure SQL only."),
            new Skill("Kubernetes", "Platform", [], [], "No project on record."),
        ],
        [],
        new DisclosurePolicy(NarrativeVoice.ThirdPerson, "Not on record.", []));
}
