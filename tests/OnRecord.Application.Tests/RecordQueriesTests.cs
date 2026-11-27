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
        Assert.Equal("migration", Assert.Single(roles[0].Projects).Id);
    }

    [Fact]
    public void GetProject_finds_by_id_or_title_words()
    {
        Assert.Equal("migration", _queries.GetProject("migration")?.Id);
        Assert.Equal("reports", _queries.GetProject("reporting")?.Id);
        Assert.Null(_queries.GetProject("blockchain"));
    }

    [Fact]
    public void FindEvidence_resolves_aliases_and_lists_projects_newest_first()
    {
        var evidence = _queries.FindEvidence("csharp");

        Assert.Equal(EvidenceStatus.Evidenced, evidence.Status);
        Assert.Equal("C#", evidence.Skill?.Name);
        Assert.Equal(["migration", "reports"], evidence.Projects.Select(p => p.Id));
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
        Assert.Equal(["C#"], matches[0].MatchedSkills);
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, matches[1].Status);
        Assert.Equal(EvidenceStatus.NotOnRecord, matches[2].Status);
        Assert.Empty(matches[2].Projects);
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
            new Role("contoso", "Contoso Ltd.", "Senior Developer", new MonthYear(2018, 4), null, null, "Platform.", ["migration"]),
        ],
        [],
        [
            new Project("reports", "Reporting API", "fabrikam", new MonthYear(2016, 5), new MonthYear(2017, 2), ["C#"], "Reports.", "Story."),
            new Project("migration", "Order platform migration", "contoso", new MonthYear(2023, 2), new MonthYear(2023, 8), ["C#"], "Moved.", "Story."),
        ],
        [
            new Skill("C#", "Languages", ["csharp"], ["reports", "migration"], null),
            new Skill("Kubernetes", "Platform", [], [], "No project on record."),
        ],
        [],
        new DisclosurePolicy(NarrativeVoice.ThirdPerson, "Not on record.", []));
}
