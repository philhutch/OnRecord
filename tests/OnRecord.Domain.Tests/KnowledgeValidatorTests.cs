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
        knowledge = knowledge with { Roles = [knowledge.Roles[0] with { ProjectIds = ["migration", "missing"] }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("roles[contoso].projects", issue.Location);
    }

    [Fact]
    public void Reports_a_project_skill_that_is_not_listed()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Projects = [knowledge.Projects[0] with { Skills = ["C#", "COBOL"] }] };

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

    [Fact]
    public void Reports_evidence_and_project_skills_that_disagree_either_way()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                knowledge.Skills[0] with { EvidenceProjectIds = [] },
                new Skill("SQL Server", "Data", [], ["migration"], null),
            ],
        };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["skills[SQL Server].evidence", "projects[migration].skills"], locations);
    }

    [Fact]
    public void Reports_a_project_listed_under_the_wrong_role_or_under_none()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Roles =
            [
                knowledge.Roles[0] with { ProjectIds = [] },
                new Role("fabrikam", "Fabrikam, Inc.", "Developer", new MonthYear(2015, 6), new MonthYear(2018, 3), null, "Reports.", ["migration"]),
            ],
        };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["roles[fabrikam].projects", "projects[migration].role"], locations);
    }

    [Fact]
    public void Reports_a_project_listed_twice_under_one_role()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Roles = [knowledge.Roles[0] with { ProjectIds = ["migration", "migration"] }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("roles[contoso].projects", issue.Location);
    }

    [Fact]
    public void Reports_a_project_end_date_without_a_start_date()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Projects = [knowledge.Projects[0] with { Start = null }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("projects[migration].start", issue.Location);
    }

    [Fact]
    public void Reports_blank_aliases_and_keywords()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills = [knowledge.Skills[0] with { Aliases = ["csharp", " "] }],
            Faq = [new FaqEntry("Remote?", "Hybrid.", ["remote", ""])],
            Policy = knowledge.Policy with { DeclinedTopics = [new DeclinedTopic("Pay", ["salary", " "], "Ask directly.")] },
        };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["skills[C#].aliases", "faq[0].keywords", "policy.declinedTopics[Pay].keywords"], locations);
    }

    [Fact]
    public void Reports_multiple_blank_aliases_only_as_blank_entries()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                knowledge.Skills[0] with { Aliases = ["csharp", "", " "] },
                new Skill("SQL", "Data", [null!, " "], [], null),
            ],
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Equal(2, issues.Count);
        Assert.Equal("skills[C#].aliases", issues[0].Location);
        Assert.Equal("Blank entries are not allowed.", issues[0].Message);
        Assert.Equal("skills[SQL].aliases", issues[1].Location);
        Assert.Equal("Blank entries are not allowed.", issues[1].Message);
    }

    [Fact]
    public void Reports_blank_and_duplicate_faq_triggers()
    {
        var knowledge = Sample.Knowledge() with
        {
            Faq =
            [
                new FaqEntry("Ramblers?", "See their site.", [], ["ramblers", " "]),
                new FaqEntry("Hiking?", "See the club.", [], [" Ramblers "]),
            ],
        };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["faq[0].triggers", "faq triggers"], locations);
    }

    [Fact]
    public void Reports_duplicate_names_that_differ_only_by_spaces()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Skills = [knowledge.Skills[0] with { Aliases = ["csharp", " CSharp "] }] };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("skills", issue.Location);
    }

    [Fact]
    public void Reports_incomplete_education()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Education = [new Education("Example State University", " ", 15)] };

        var locations = KnowledgeValidator.Validate(knowledge).Select(i => i.Location).ToList();
        Assert.Equal(["education[0].credential", "education[0].year"], locations);
    }

    [Fact]
    public void Reports_small_talk_phrases_that_are_blank_or_used_twice()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Policy = knowledge.Policy with
            {
                SmallTalk =
                [
                    new SmallTalkReply("greeting", ["hi", "Hello!"], "Hi!"),
                    new SmallTalkReply("other", ["hello", "?!"], ""),
                ],
            },
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Contains(issues, i => i.Location == "policy.smallTalk[other].reply");
        Assert.Contains(issues, i => i.Location == "policy.smallTalk[other].phrases");
        Assert.Contains(issues, i => i.Location == "policy.smallTalk phrases" && i.Message.Contains("hello", StringComparison.Ordinal));
    }

    [Fact]
    public void Reports_overview_highlights_and_core_skills_that_are_not_on_record()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Profile = knowledge.Profile with { Highlights = ["migration", "missing"], CoreSkills = ["csharp"] },
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Equal(2, issues.Count);
        Assert.Contains(issues, i => i.Location == "profile.highlights" && i.Message.Contains("missing", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.Location == "profile.coreSkills" && i.Message.Contains("alias", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("../photo.jpg")]
    [InlineData("/etc/photo.jpg")]
    [InlineData("C:/photo.jpg")]
    [InlineData("images\\photo.jpg")]
    [InlineData("photo.gif")]
    [InlineData(".hidden/photo.jpg")]
    public void Reports_a_photo_outside_the_folder_or_of_another_type(string path)
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Profile = knowledge.Profile with { Photo = new ProfilePhoto(path, "Jordan") } };

        var issue = Assert.Single(KnowledgeValidator.Validate(knowledge));
        Assert.Equal("profile.photo.path", issue.Location);
    }

    [Fact]
    public void Accepts_a_photo_in_a_subfolder_with_alt_text()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with { Profile = knowledge.Profile with { Photo = new ProfilePhoto("images/jordan.webp", "Jordan Sample") } };

        Assert.Empty(KnowledgeValidator.Validate(knowledge));
    }

    [Fact]
    public void Reports_blank_list_items_instead_of_throwing()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Profile = knowledge.Profile with { Highlights = ["migration", null!], CoreSkills = [null!, "C#"] },
            Policy = knowledge.Policy with { SmallTalk = [new SmallTalkReply("greeting", ["hi", null!], "Hi!")] },
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Contains(issues, i => i.Location == "profile.highlights");
        Assert.Contains(issues, i => i.Location == "profile.coreSkills");
        Assert.Contains(issues, i => i.Location == "policy.smallTalk[greeting].phrases");
    }

    [Fact]
    public void Accepts_matchCase_names_including_the_skills_own_name()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frontend", ["react.js"], [], null) { MatchCase = ["React"] },
                new Skill("REST APIs", "Architecture", ["rest api"], [], null) { MatchCase = ["REST"] },
            ],
        };

        Assert.Empty(KnowledgeValidator.Validate(knowledge));
    }

    [Fact]
    public void Reports_blank_and_duplicate_matchCase_entries()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frontend", [], [], null) { MatchCase = ["React", " "] },
                new Skill("REST APIs", "Architecture", ["rest api"], [], null) { MatchCase = ["REST", " rest "] },
            ],
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Equal(2, issues.Count);
        Assert.Equal("skills[React].matchCase", issues[0].Location);
        Assert.Equal("Blank entries are not allowed.", issues[0].Message);
        Assert.Equal("skills[REST APIs].matchCase", issues[1].Location);
        Assert.Contains("REST", issues[1].Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reports_matchCase_name_duplicated_in_aliases_or_another_skill()
    {
        var knowledge = Sample.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("REST APIs", "Architecture", ["rest"], [], null) { MatchCase = ["REST"] },
                new Skill("Go", "Languages", [], [], null) { MatchCase = ["Go", "C#"] },
            ],
        };

        var issues = KnowledgeValidator.Validate(knowledge);

        Assert.Contains(issues, i => i.Location == "skills" && i.Message.Contains("rest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Location == "skills" && i.Message.Contains("C#", StringComparison.OrdinalIgnoreCase));
    }
}
