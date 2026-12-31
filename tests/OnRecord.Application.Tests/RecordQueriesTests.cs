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

    [Theory]
    [InlineData("Hi", "greeting")]
    [InlineData("hi!", "greeting")]
    [InlineData("  HELLO  ", "greeting")]
    [InlineData("Hey   there :)", "greeting")]
    [InlineData("Thank you.", "thanks")]
    [InlineData("bye!", "goodbye")]
    [InlineData("hey-there", "greeting")] // punctuation separates words
    [InlineData("hey,there", "greeting")]
    [InlineData("Thats all.", "goodbye")] // apostrophes are dropped without a break
    [InlineData("that\u2019s all", "goodbye")]
    public void MatchSmallTalk_ignores_case_punctuation_and_spacing(string message, string name)
    {
        Assert.Equal(name, _queries.MatchSmallTalk(message)?.Name);
    }

    [Theory]
    [InlineData("Hi, has Jordan used Azure SQL?")] // a question, not small talk
    [InlineData("hey")] // not one of the phrases
    [InlineData("thanks for nothing, what's the salary?")]
    [InlineData("?!")]
    [InlineData("")]
    public void MatchSmallTalk_needs_the_whole_message_to_be_a_phrase(string message)
    {
        Assert.Null(_queries.MatchSmallTalk(message));
    }

    [Fact]
    public void GetOverview_features_the_newest_projects_and_best_evidenced_skills_by_default()
    {
        var overview = _queries.GetOverview();

        Assert.Equal("Jordan Sample", overview.Name);
        Assert.Equal("Senior Backend Developer", overview.Headline);
        Assert.Equal("Two weeks", overview.Availability);
        Assert.Null(overview.Photo);
        Assert.Equal(["platform", "migration", "reports"], overview.Highlights.Select(p => p.Id));
        Assert.Equal("Contoso Ltd.", overview.Highlights[0].Employer);

        // Most projects first, then file order; Kubernetes has no project, so it is left out.
        Assert.Equal(["C#", "Microsoft Azure", "Azure SQL", "SQL Server"], overview.CoreSkills);
        Assert.Equal(
            [new OverviewRole("Contoso Ltd.", "Senior Developer", "2018-04 to present"), new OverviewRole("Fabrikam, Inc.", "Developer", "2015-06 to 2018-03")],
            overview.Roles);
    }

    [Fact]
    public void GetOverview_uses_the_profiles_highlights_core_skills_and_photo_in_order()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Profile = knowledge.Profile with
            {
                Highlights = ["reports", "migration"],
                CoreSkills = ["kubernetes", "C#"],
                Photo = new ProfilePhoto("photo.jpg", "Jordan smiling"),
            },
        };

        var overview = new RecordQueries(knowledge).GetOverview();

        Assert.Equal(["reports", "migration"], overview.Highlights.Select(p => p.Id));
        Assert.Equal(["Kubernetes", "C#"], overview.CoreSkills); // the skill's own spelling
        Assert.Equal(new ProfilePhoto("photo.jpg", "Jordan smiling"), overview.Photo);
    }

    [Fact]
    public void ListSkills_groups_skills_by_category_in_file_order()
    {
        var categories = _queries.ListSkills();

        Assert.Equal(["Languages", "Data", "Cloud", "Platform"], categories.Select(c => c.Category));
        Assert.Equal(["Azure SQL", "SQL Server"], categories[1].Skills.Select(s => s.Name));

        var sqlServer = categories[1].Skills[1];
        Assert.Equal(["sql", "t-sql"], sqlServer.Aliases);
        Assert.Equal(1, sqlServer.ProjectCount);
        Assert.Null(categories[1].Skills[0].Aliases); // no aliases: left out to keep the list short

        var azure = categories[2].Skills.Single();
        Assert.Equal(2, azure.ProjectCount);
        Assert.Equal("App Service and Azure SQL only.", azure.Note);

        var kubernetes = categories[3].Skills.Single();
        Assert.Equal(0, kubernetes.ProjectCount); // listed without evidence
    }

    [Fact]
    public void ListSkills_names_are_the_ones_find_evidence_accepts()
    {
        var names = _queries.ListSkills()
            .SelectMany(c => c.Skills)
            .SelectMany(s => (s.Aliases ?? []).Prepend(s.Name));

        Assert.All(names, name => Assert.NotEqual(EvidenceStatus.NotOnRecord, _queries.FindEvidence(name).Status));
    }

    [Fact]
    public void ListSkills_merges_categories_that_differ_only_in_case_or_spaces()
    {
        var knowledge = Knowledge() with
        {
            Skills =
            [
                new Skill("C#", "Languages", [], [], null),
                new Skill("Azure SQL", "Data", [], [], null),
                new Skill("F#", " languages ", [], [], null),
            ],
        };

        var categories = new RecordQueries(knowledge).ListSkills();

        Assert.Equal(["Languages", "Data"], categories.Select(c => c.Category));
        Assert.Equal(["C#", "F#"], categories[0].Skills.Select(s => s.Name));
    }

    [Fact]
    public void ListEducation_keeps_file_order_for_the_same_year_and_for_undated_entries()
    {
        var knowledge = Knowledge() with
        {
            Education =
            [
                new Education("Undated A", "Course", null),
                new Education("Same year A", "Course", 2020),
                new Education("Undated B", "Course", null),
                new Education("Same year B", "Course", 2020),
            ],
        };

        var education = new RecordQueries(knowledge).ListEducation();

        Assert.Equal(["Same year A", "Same year B", "Undated A", "Undated B"], education.Select(e => e.Institution));
    }

    [Fact]
    public void ListEducation_puts_the_most_recent_first_and_undated_last()
    {
        var education = _queries.ListEducation();

        Assert.Equal([2021, 2015, null], education.Select(e => e.Year));
        Assert.Equal("Example Community College", education[2].Institution);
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
    public void GetProjectDetail_adds_the_role_and_its_period()
    {
        var detail = _queries.GetProjectDetail("migration");

        Assert.NotNull(detail);
        Assert.Equal("migration", detail.Id);
        Assert.NotNull(detail.Role);
        Assert.False(string.IsNullOrWhiteSpace(detail.Role.Period));
        Assert.Null(_queries.GetProjectDetail("blockchain"));
    }

    [Fact]
    public void GetProjectDetail_gives_the_projects_own_role_when_two_roles_at_one_employer_follow_each_other()
    {
        var knowledge = Knowledge() with
        {
            Roles =
            [
                new Role("contoso-dev", "Contoso Ltd.", "Developer", new MonthYear(2018, 4), new MonthYear(2022, 12), null, "Built.", ["migration"]),
                new Role("contoso-lead", "Contoso Ltd.", "Technical Lead", new MonthYear(2023, 1), null, null, "Leads.", ["platform"]),
            ],
            Projects =
            [
                new Project("migration", "Order platform migration", "contoso-dev", new MonthYear(2021, 2), new MonthYear(2021, 8), ["C#"], "Moved.", "Story."),
                new Project("platform", "Tenant platform", "contoso-lead", new MonthYear(2024, 1), null, ["C#"], "Ongoing.", "Story."),
            ],
        };
        var queries = new RecordQueries(knowledge);

        var detail = queries.GetProjectDetail("migration");
        var experience = queries.ListExperience();

        // The first role ends in a promotion, not in leaving: list_experience shows the later role at the same employer.
        Assert.Equal(new ProjectRole("Contoso Ltd.", "Developer", "2018-04 to 2022-12"), detail?.Role);
        Assert.Equal(["Technical Lead", "Developer"], experience.Where(e => e.Employer == "Contoso Ltd.").Select(e => e.Title));
        Assert.EndsWith("to present", experience[0].Period);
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
    public void SkillsNamedIn_gives_each_skill_in_the_words_of_the_text()
    {
        var queries = new RecordQueries(Knowledge());

        var named = queries.SkillsNamedIn("Has Jordan used CSHARP with azure sql?");

        Assert.Equal(["CSHARP", "azure sql"], named);
        Assert.All(named, n => Assert.Equal(EvidenceStatus.Evidenced, queries.FindEvidence(n).Status));
        Assert.Empty(queries.SkillsNamedIn("Has Jordan used Kafka?"));
    }

    [Fact]
    public void MatchCase_skills_match_names_only_in_postings_and_ignore_case_in_direct_lookups()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frontend", ["react.js"], ["platform"], null) { MatchCase = ["React"] },
                new Skill("Authorization", "Security", [], ["platform"], null) { MatchCase = ["Authorization"] },
                new Skill("REST APIs", "Architecture", ["rest api", "restful"], ["reports"], null) { MatchCase = ["REST"] },
                new Skill("Go", "Languages", [], ["platform"], null) { MatchCase = ["Go"] },
            ],
        };
        var queries = new RecordQueries(knowledge);

        var matched = queries.MatchRequirements(
        [
            "React quickly when something breaks",
            "React **quickly** when something breaks",
            "● React quickly when something breaks",
            "**React quickly**",
            "Valid work authorization",
            "Authorization to work in the US",
            "Go the extra mile",
            "Work with the rest of the team",
            "Rest of the team is remote",
            "React or Vue",
            "React\u00A0or\u00A0Vue",
            "React experience",
            "React\u00A0experience",
            "React developer",
            "React hooks",
            "React UI development",
            "React front-end work",
            "React programming",
            "React hands-on experience",
            "React strongly preferred",
            "React nice to have",
            "React would be a plus",
            "React family of libraries",
            "React 18",
            "React\u00A018",
            "React skills required",
            "React is a plus",
            "Senior React developer",
            "SOAP and REST",
            "REST, GraphQL or gRPC",
            "Experience with react.js",
            "Build a REST API",
            "Authentication and Authorization",
        ]);

        Assert.Equal(
            [
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.NotOnRecord,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
                EvidenceStatus.Evidenced,
            ],
            matched.Requirements.Select(r => r.Status));

        Assert.Equal(("React", (string?)null), (matched.Requirements[9].Skills[0].Name, matched.Requirements[9].Skills[0].MatchedTerm));
        Assert.Equal(("React", (string?)null), (matched.Requirements[11].Skills[0].Name, matched.Requirements[11].Skills[0].MatchedTerm));
        Assert.Equal(("REST APIs", "REST"), (matched.Requirements[28].Skills[0].Name, matched.Requirements[28].Skills[0].MatchedTerm));
        Assert.Equal(("REST APIs", "REST"), (matched.Requirements[29].Skills[0].Name, matched.Requirements[29].Skills[0].MatchedTerm));
        Assert.Equal(("React", "react.js"), (matched.Requirements[30].Skills[0].Name, matched.Requirements[30].Skills[0].MatchedTerm));
        Assert.Equal(("REST APIs", "REST API"), (matched.Requirements[31].Skills[0].Name, matched.Requirements[31].Skills[0].MatchedTerm));
        Assert.Equal(("Authorization", (string?)null), (matched.Requirements[32].Skills[0].Name, matched.Requirements[32].Skills[0].MatchedTerm));

        Assert.Empty(queries.MatchLine("React quickly when something breaks").Places);
        Assert.Empty(queries.MatchLine("Valid work authorization").Places);
        Assert.Equal("REST APIs", Assert.Single(queries.MatchLine("SOAP and REST").Places).Skill);

        // Direct lookups and lowercase chat questions still find them.
        Assert.Equal(("React", EvidenceStatus.Evidenced), (queries.FindEvidence("react").Skill!.Name, queries.FindEvidence("react").Status));
        Assert.Equal(("REST APIs", EvidenceStatus.Evidenced), (queries.FindEvidence("rest").Skill!.Name, queries.FindEvidence("rest").Status));
        Assert.Equal(("Authorization", EvidenceStatus.Evidenced), (queries.FindEvidence("authorization").Skill!.Name, queries.FindEvidence("authorization").Status));

        Assert.Empty(queries.SkillsNamedIn("React quickly when something breaks"));
        Assert.Empty(queries.SkillsNamedIn("Work with the rest of the team"));
        Assert.Equal(["REST"], queries.SkillsNamedIn("SOAP and REST"));
        Assert.Equal(["react"], queries.SkillsNamedIn("what react work has Jordan done?", ignoreCase: true));
        Assert.Equal(["rest"], queries.SkillsNamedIn("has Jordan built rest services?", ignoreCase: true));

        // ListSkills includes extra matchCase names as aliases without repeating a skill's own name.
        var listings = queries.ListSkills().SelectMany(c => c.Skills).ToDictionary(s => s.Name);
        Assert.Equal(["react.js"], listings["React"].Aliases);
        Assert.Null(listings["Authorization"].Aliases);
        Assert.Equal(["rest api", "restful", "REST"], listings["REST APIs"].Aliases);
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
    public void MatchRequirements_gives_every_skill_a_status_of_its_own()
    {
        var match = Assert.Single(_queries.MatchRequirements(["C# on Kubernetes"]).Requirements);

        // The projects show C#, and none of them Kubernetes.
        Assert.Equal(EvidenceStatus.Evidenced, match.Status);
        Assert.Equal(
            [("C#", EvidenceStatus.Evidenced), ("Kubernetes", EvidenceStatus.ListedWithoutEvidence)],
            match.Skills.Select(s => (s.Name, s.Status)));
    }

    [Theory]
    [InlineData("C#, T-SQL or SQL Server on kubernetes", "C#=C#|T-SQL=SQL Server|SQL Server=SQL Server|kubernetes=Kubernetes")]
    [InlineData("C# or csharp: c# it is", "C#=C#|csharp=C#|c#=C#")]
    [InlineData("Azure SQL", "Azure SQL=Azure SQL")]
    [InlineData("Microsoft Azure", "Microsoft Azure=Microsoft Azure")]
    [InlineData("Microsoft Azure SQL", "Microsoft Azure=Microsoft Azure|Azure SQL=Azure SQL")]
    [InlineData("Kafka", "")]
    public void MatchLine_finds_every_place_that_names_a_skill(string line, string expected)
    {
        var places = _queries.MatchLine(line).Places;

        Assert.Equal(expected, string.Join('|', places.Select(p => $"{line.Substring(p.Start, p.Length)}={p.Skill}")));
        Assert.All(places, p => Assert.Equal(p.Skill == "Kubernetes" ? EvidenceStatus.ListedWithoutEvidence : EvidenceStatus.Evidenced, p.Status));
        Assert.All(places, p => Assert.Equal(_queries.FindEvidence(p.Skill).Skill!.Note, p.Note));
    }

    [Theory]
    [InlineData("C# with SQL Server", "reports: C#, SQL Server|platform: C#|migration: C#")]
    [InlineData("C#, Azure and SQL Server", "platform: C#, Microsoft Azure|reports: C#, SQL Server|migration: C#, Microsoft Azure")]
    [InlineData("Kubernetes", "")]
    [InlineData("Kafka", "")]
    public void MatchLine_gives_every_skill_a_project_before_one_that_adds_nothing_new(string line, string expected) =>
        Assert.Equal(expected, Shown(_queries.MatchLine(line)));

    [Fact]
    public void MatchLine_puts_the_closest_of_equal_projects_first()
    {
        var closeness = new Dictionary<string, double> { ["reports"] = 0.9, ["migration"] = 0.2 };

        Assert.Equal("platform: C#|migration: C#|reports: C#", Shown(_queries.MatchLine("C#")));
        Assert.Equal("reports: C#|migration: C#|platform: C#", Shown(_queries.MatchLine("C#", closeness)));

        // A close project never goes ahead of one that shows more of the line's skills.
        Assert.Equal("migration: C#, Azure SQL|reports: C#|platform: C#", Shown(_queries.MatchLine("C# with Azure SQL", closeness)));
    }

    private static string Shown(LineMatch match) => string.Join('|', match.Projects.Select(p => $"{p.Id}: {string.Join(", ", p.Skills)}"));

    [Fact]
    public void CheckQuestion_returns_an_approved_answer_word_for_word()
    {
        var candidate = Assert.Single(_queries.CheckQuestion("Would Jordan RELOCATE for the right role?").Candidates);
        Assert.False(candidate.Triggered);

        Assert.Equal(QuestionCandidateKind.ApprovedAnswer, candidate.Kind);
        Assert.Equal("Jordan prefers hybrid work in the Seattle area.", candidate.Reply);
        Assert.Equal("relocate", candidate.MatchedKeyword);
        Assert.Equal("Is Jordan open to relocating?", candidate.FaqQuestion);
        Assert.Null(candidate.DeclinedTopic);
    }

    [Theory]
    [InlineData("Who are the Ramblers?")]
    [InlineData("Would Jordan relocation-wise move for the RAMBLERS and what's the pay?")]
    public void CheckQuestion_gives_only_the_triggered_answer_whatever_else_matches(string question)
    {
        var candidate = Assert.Single(_queries.CheckQuestion(question).Candidates);

        Assert.Equal(QuestionCandidateKind.ApprovedAnswer, candidate.Kind);
        Assert.Equal("ramblers", candidate.MatchedKeyword);
        Assert.True(candidate.Triggered);
        Assert.Equal("The Ramblers have their own site at https://example.com/ramblers.", candidate.Reply);
    }

    [Theory]
    [InlineData("Has Jordan met a rambler?")]
    [InlineData("Any ramblersclub news?")]
    [InlineData("")]
    public void MatchTrigger_needs_the_whole_word(string message)
    {
        Assert.Null(_queries.MatchTrigger(message));
    }

    [Fact]
    public void CheckQuestion_lists_approved_answers_before_declined_topics()
    {
        var candidates = _queries.CheckQuestion("Do Jordan's family commitments rule out evenings?").Candidates;

        Assert.Equal(
            [(QuestionCandidateKind.ApprovedAnswer, "family commitments"), (QuestionCandidateKind.DeclinedTopic, "family")],
            candidates.Select(c => (c.Kind, c.MatchedKeyword)));
        Assert.Equal("Personal life", candidates[1].DeclinedTopic);
    }

    [Fact]
    public void CheckQuestion_puts_an_approved_answer_ahead_of_a_longer_declined_keyword()
    {
        var candidates = _queries.CheckQuestion("Would Jordan relocate for a higher hourly rate?").Candidates;

        Assert.Equal(["relocate", "hourly rate"], candidates.Select(c => c.MatchedKeyword));
        Assert.Equal(QuestionCandidateKind.ApprovedAnswer, candidates[0].Kind);
    }

    [Fact]
    public void CheckQuestion_matches_an_faq_question_without_keywords()
    {
        var candidate = Assert.Single(_queries.CheckQuestion("does jordan want to move into management").Candidates);

        Assert.Equal("Jordan prefers technical leadership.", candidate.Reply);
        Assert.Equal("Does Jordan want to move into management?", candidate.FaqQuestion);
        Assert.Equal("Does Jordan want to move into management", candidate.MatchedKeyword);
    }

    [Fact]
    public void CheckQuestion_orders_each_kind_by_longest_keyword_then_file_order()
    {
        var longer = _queries.CheckQuestion("Would Jordan relocate given family commitments?").Candidates;
        var tie = _queries.CheckQuestion("Would Jordan relocate to work evenings?").Candidates; // both keywords are 8 letters

        Assert.Equal(["Can Jordan work evenings?", "Is Jordan open to relocating?"], longer.Select(c => c.FaqQuestion).Take(2));
        Assert.Equal(["Is Jordan open to relocating?", "Can Jordan work evenings?"], tie.Select(c => c.FaqQuestion));
    }

    [Theory]
    [InlineData("What salary is Jordan after?", "Compensation", "salary")]
    [InlineData("What's Jordan's hourly rate?", "Compensation", "hourly rate")]
    [InlineData("Does Jordan have children?", "Personal life", "children")]
    public void CheckQuestion_returns_a_declined_topic_with_its_reply(string question, string topic, string keyword)
    {
        var candidate = Assert.Single(_queries.CheckQuestion(question).Candidates);

        Assert.Equal(QuestionCandidateKind.DeclinedTopic, candidate.Kind);
        Assert.Equal(topic, candidate.DeclinedTopic);
        Assert.Equal(keyword, candidate.MatchedKeyword);
        Assert.Null(candidate.FaqQuestion);
    }

    [Fact]
    public void CheckQuestion_returns_a_keyword_used_in_another_sense_for_the_caller_to_reject()
    {
        var candidate = Assert.Single(_queries.CheckQuestion("How did the platform report its age of data?").Candidates);

        Assert.Equal("Personal life", candidate.DeclinedTopic); // a candidate, not a verdict
    }

    [Theory]
    [InlineData("What error rate did the tenant platform reach?")] // "rate" alone is not a keyword
    [InlineData("Did Jordan build the payments API?")] // "pay" is not in "payments"
    [InlineData("Which pages did Jordan design?")] // "age" is not in "pages"
    [InlineData("Has Jordan used Azure SQL?")]
    [InlineData("   ")]
    public void CheckQuestion_returns_no_candidates_for_questions_the_record_answers(string question)
    {
        Assert.Empty(_queries.CheckQuestion(question).Candidates);
    }

    [Fact]
    public void CheckQuestion_rejects_null()
    {
        Assert.Throws<ArgumentNullException>(() => _queries.CheckQuestion(null!));
    }

    internal static KnowledgeBase Knowledge() => new(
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
        [
            new Education("Example Community College", "Diploma, Programming", null),
            new Education("Example State University", "B.Sc. Computer Science", 2015),
            new Education("Example Online Academy", "Cloud certificate", 2021),
        ],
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
            new FaqEntry("Anything about the Ramblers", "The Ramblers have their own site at https://example.com/ramblers.", [], ["ramblers"]),
        ],
        new DisclosurePolicy(
            NarrativeVoice.ThirdPerson,
            "Not on record.",
            [
                new DeclinedTopic("Compensation", ["salary", "pay", "hourly rate"], "Jordan is happy to discuss compensation directly."),
                new DeclinedTopic("Personal life", ["family", "children", "age"], "The focus here is Jordan's work."),
            ])
        {
            SmallTalk =
            [
                new SmallTalkReply("greeting", ["hi", "hello", "hey there"], "Hi! Ask me anything about Jordan's experience."),
                new SmallTalkReply("thanks", ["thanks", "thank you"], "You're welcome."),
                new SmallTalkReply("goodbye", ["bye", "goodbye", "that's all"], "Thanks for stopping by."),
            ],
        });
}
