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
    public void GetProject_matches_title_words_in_any_order_with_gaps_and_word_starts()
    {
        Assert.Equal("migration", _queries.GetProject("order migration")?.Id);
        Assert.Null(_queries.GetProject("migration of the order platform")); // every word must be in the title
        Assert.Equal("migration", _queries.GetProject("migr order")?.Id);
        Assert.Equal("platform", _queries.GetProject("platform tenant")?.Id);
        Assert.Equal("reports", _queries.GetProject("api reports")?.Id); // "reports" is only in the id
        Assert.Null(_queries.GetProject("order blockchain"));
        Assert.Null(_queries.GetProject(" - "));
    }

    [Fact]
    public void GetProject_keeps_short_words_and_symbols_from_matching_by_accident()
    {
        Assert.Null(_queries.GetProject("rep api")); // under four letters, "rep" must be a whole word
        Assert.Null(_queries.GetProject("F#"));
        Assert.Null(_queries.GetProject("C++ platform"));
    }

    [Fact]
    public void GetProject_finds_an_id_in_any_case()
    {
        Assert.Equal("reports", _queries.GetProject("REPORTS")?.Id);
    }

    [Fact]
    public void FindEvidence_resolves_aliases_and_lists_ongoing_work_first_then_newest()
    {
        var evidence = _queries.FindEvidence("csharp");

        Assert.Equal(EvidenceStatus.Evidenced, evidence.Status);
        Assert.Equal("C#", evidence.Skill?.Name);
        Assert.Equal("Languages", evidence.Skill?.Category);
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
        ]).Requirements;

        Assert.Equal(3, matches.Count);
        Assert.Equal(EvidenceStatus.Evidenced, matches[0].Status);
        Assert.Equal("C#", Assert.Single(matches[0].Skills).Name);
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, matches[1].Status);
        Assert.Equal("No project on record.", Assert.Single(matches[1].Skills).Note);
        Assert.Equal(EvidenceStatus.NotOnRecord, matches[2].Status);
        Assert.Empty(matches[2].ProjectIds);
    }

    [Fact]
    public void MatchRequirements_lists_each_cited_project_once_in_the_order_first_cited()
    {
        var result = _queries.MatchRequirements(["SQL Server", "C#", "Azure"]);

        Assert.Equal(["reports"], result.Requirements[0].ProjectIds);
        Assert.Equal(["platform", "migration", "reports"], result.Requirements[1].ProjectIds);
        Assert.Equal(["platform", "migration"], result.Requirements[2].ProjectIds);
        Assert.Equal(["reports", "platform", "migration"], result.Projects.Select(p => p.Id));
        Assert.Equal("Contoso Ltd.", result.Projects[1].Employer);
    }

    [Fact]
    public void MatchRequirements_cites_only_the_best_projects_and_counts_the_rest()
    {
        var result = _queries.MatchRequirements(["C#", "SQL Server"], projectsPerRequirement: 1);

        Assert.Equal(["platform"], result.Requirements[0].ProjectIds);
        Assert.Equal(2, result.Requirements[0].MoreProjects);
        Assert.Null(result.Requirements[1].MoreProjects);
        Assert.Equal(["platform", "reports"], result.Projects.Select(p => p.Id));
        Assert.Null(_queries.MatchRequirements(["C#"]).Requirements[0].MoreProjects);
        Assert.Throws<ArgumentOutOfRangeException>(() => _queries.MatchRequirements(["C#"], 0));
    }

    [Fact]
    public void MatchRequirements_prefers_a_longer_skill_name_over_a_shorter_one_inside_it()
    {
        var match = Assert.Single(_queries.MatchRequirements(["Azure SQL"]).Requirements);

        var skill = Assert.Single(match.Skills);
        Assert.Equal("Azure SQL", skill.Name);
        Assert.Null(skill.MatchedTerm);
    }

    [Fact]
    public void MatchRequirements_says_which_term_matched_and_passes_on_the_skill_note()
    {
        var match = Assert.Single(_queries.MatchRequirements(["Azure Cosmos DB"]).Requirements);

        var skill = Assert.Single(match.Skills);
        Assert.Equal("Microsoft Azure", skill.Name);
        Assert.Equal("Azure", skill.MatchedTerm);
        Assert.Equal("App Service and Azure SQL only.", skill.Note);
    }

    [Fact]
    public void MatchRequirements_ranks_projects_showing_more_of_the_matched_skills_first()
    {
        var match = Assert.Single(_queries.MatchRequirements(["C# with SQL Server"]).Requirements);

        Assert.Equal(["C#", "SQL Server"], match.Skills.Select(s => s.Name));
        Assert.Equal(["reports", "platform", "migration"], match.ProjectIds);
    }

    [Fact]
    public void CheckQuestion_returns_an_approved_answer_word_for_word()
    {
        var check = _queries.CheckQuestion("Would Jordan RELOCATE for the right role?");

        Assert.Equal(QuestionCheckOutcome.ApprovedAnswer, check.Outcome);
        Assert.Equal("Jordan prefers hybrid work in the Seattle area.", check.Reply);
        Assert.Equal("relocate", check.MatchedKeyword);
        Assert.Equal("Is Jordan open to relocating?", check.FaqQuestion);
        Assert.Null(check.DeclinedTopic);
    }

    [Fact]
    public void CheckQuestion_prefers_an_approved_answer_over_a_declined_topic()
    {
        var check = _queries.CheckQuestion("Do Jordan's family commitments rule out evenings?");

        Assert.Equal(QuestionCheckOutcome.ApprovedAnswer, check.Outcome);
        Assert.Equal("Can Jordan work evenings?", check.FaqQuestion);
        Assert.Equal("family commitments", check.MatchedKeyword);
    }

    [Fact]
    public void CheckQuestion_matches_an_faq_question_without_keywords()
    {
        var check = _queries.CheckQuestion("does jordan want to move into management");

        Assert.Equal(QuestionCheckOutcome.ApprovedAnswer, check.Outcome);
        Assert.Equal("Jordan prefers technical leadership.", check.Reply);
        Assert.Equal("Does Jordan want to move into management?", check.FaqQuestion);
        Assert.Equal("Does Jordan want to move into management", check.MatchedKeyword);
    }

    [Fact]
    public void CheckQuestion_prefers_the_longest_keyword_across_entries_then_file_order()
    {
        var longer = _queries.CheckQuestion("Would Jordan relocate given family commitments?");
        var tie = _queries.CheckQuestion("Would Jordan relocate to work evenings?"); // "relocate" and "evenings" are both 8 letters

        Assert.Equal("Can Jordan work evenings?", longer.FaqQuestion);
        Assert.Equal("family commitments", longer.MatchedKeyword);
        Assert.Equal("Is Jordan open to relocating?", tie.FaqQuestion);
    }

    [Fact]
    public void CheckQuestion_puts_an_faq_match_ahead_of_a_longer_declined_keyword()
    {
        var check = _queries.CheckQuestion("Would Jordan relocate for a higher hourly rate?");

        Assert.Equal(QuestionCheckOutcome.ApprovedAnswer, check.Outcome);
        Assert.Equal("relocate", check.MatchedKeyword);
    }

    [Fact]
    public void CheckQuestion_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => _queries.CheckQuestion(null!));
    }

    [Theory]
    [InlineData("What salary is Jordan after?", "Compensation", "salary")]
    [InlineData("What's Jordan's hourly rate?", "Compensation", "hourly rate")]
    [InlineData("Does Jordan have children?", "Personal life", "children")]
    public void CheckQuestion_declines_a_declined_topic_with_its_reply(string question, string topic, string keyword)
    {
        var check = _queries.CheckQuestion(question);

        Assert.Equal(QuestionCheckOutcome.Declined, check.Outcome);
        Assert.Equal(topic, check.DeclinedTopic);
        Assert.Equal(keyword, check.MatchedKeyword);
        Assert.Null(check.FaqQuestion);
        Assert.NotNull(check.Reply);
    }

    [Theory]
    [InlineData("What error rate did the tenant platform reach?")] // "rate" alone is not a keyword
    [InlineData("Did Jordan build the payments API?")] // "pay" is not in "payments"
    [InlineData("Which pages did Jordan design?")] // "age" is not in "pages"
    [InlineData("Has Jordan used Azure SQL?")]
    [InlineData("   ")]
    public void CheckQuestion_returns_no_match_for_questions_the_record_answers(string question)
    {
        var check = _queries.CheckQuestion(question);

        Assert.Equal(QuestionCheckOutcome.NoMatch, check.Outcome);
        Assert.Null(check.Reply);
        Assert.Null(check.MatchedKeyword);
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
        [
            new FaqEntry("Is Jordan open to relocating?", "Jordan prefers hybrid work in the Seattle area.\n", ["relocate", "relocation"]),
            new FaqEntry(
                "Can Jordan work evenings?",
                "Jordan keeps a few hours of overlap with other time zones; family commitments keep most evenings free.",
                ["evenings", "family commitments"]),
            new FaqEntry("Does Jordan want to move into management?", "Jordan prefers technical leadership.", []),
        ],
        new DisclosurePolicy(
            NarrativeVoice.ThirdPerson,
            "Not on record.",
            [
                new DeclinedTopic("Compensation", ["salary", "pay", "hourly rate"], "Jordan is happy to discuss compensation directly."),
                new DeclinedTopic("Personal life", ["family", "children", "age"], "The focus here is Jordan's work."),
            ]));
}
