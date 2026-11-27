using OnRecord.Domain.Knowledge;

namespace OnRecord.Domain.Tests;

public class KnowledgeValidatorTests
{
    [Fact]
    public void A_consistent_knowledge_base_has_no_issues()
    {
        Assert.Empty(KnowledgeValidator.Validate(Sample.Knowledge()));
    }

    [Fact]
    public void Reports_a_role_that_points_at_a_missing_project()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Roles = [knowledge.Roles[0] with { ProjectIds = ["missing"] }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("roles[contoso].projects", issue.Location);
    }

    [Fact]
    public void Reports_a_project_skill_that_is_not_listed()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Projects = [knowledge.Projects[0] with { Skills = ["COBOL"] }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Contains("COBOL", issue.Message);
    }

    [Fact]
    public void Reports_dates_that_run_backwards()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Roles = [knowledge.Roles[0] with { End = new MonthYear(2010, 1) }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("roles[contoso].end", issue.Location);
    }

    [Fact]
    public void Reports_duplicate_skill_names_and_aliases_ignoring_case()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills = [.. knowledge.Skills, new Skill("Sharp", "Languages", ["c#"], [], null)],
        };

        Assert.Contains(KnowledgeValidator.Validate(knowledge), i => i.Location == "skills" && i.Message.Contains("c#", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Reports_a_missing_email_and_an_empty_unknown_answer()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Profile = knowledge.Profile with { Contact = new ContactInfo("not-an-email", null) },
            Policy = knowledge.Policy with { UnknownAnswer = " " },
        };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["profile.contact.email", "policy.unknownAnswer"], locations);
    }
}
