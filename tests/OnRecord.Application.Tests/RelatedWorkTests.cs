using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.JobMatch;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Search;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>
/// The related work that a chat model points to: what it is asked, which of its answers reach the page, and what happens without one.
/// </summary>
public class RelatedWorkTests
{
    private readonly FakeGuard _guard = new();
    private readonly FakeLog _log = new();
    private readonly JobMatchOptions _options = new() { RelatedWork = new RelatedWorkOptions { Enabled = true } };
    private readonly List<Exception> _failures = [];

    internal static KnowledgeBase Knowledge() => RecordQueriesTests.Knowledge() with
    {
        Roles =
        [
            new Role("contoso", "Contoso Ltd.", "Senior Developer and Technical Lead", new MonthYear(2018, 4), null, null,
                "Backend developer, then technical lead, on a multi-tenant order management SaaS. Set technical direction for a team of five.", ["migration", "sign-in"]),
            new Role("fabrikam", "Fabrikam, Inc.", "Developer", new MonthYear(2015, 6), new MonthYear(2018, 3), null, "Built internal reporting tools.", ["reports"]),
        ],
        Projects =
        [
            new Project("migration", "Order platform migration", "contoso", new MonthYear(2023, 2), new MonthYear(2023, 8), ["C#", "Azure SQL", "Technical leadership"],
                "Moved the order domain to Azure SQL over six months while customers kept using the product.",
                """
                ## What

                The order domain lived in a shared database.

                ## How

                - Released in stages behind **feature flags**, so each step
                  could be rolled back
                - .NET services read from both stores [during the move](https://example.com/move).
                """),
            new Project("sign-in", "Multi-tenant sign-in", "contoso", new MonthYear(2021, 1), new MonthYear(2021, 9), ["C#", "OpenID Connect"],
                "Added single sign-on for each customer.", "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping."),
            new Project("reports", "Reporting API", "fabrikam", new MonthYear(2016, 5), new MonthYear(2017, 2), ["C#", "SQL Server"],
                "Built a REST API that replaced hand-run SQL reports.", "Wrote parameterised SQL Server queries."),
        ],
        Skills =
        [
            new Skill("C#", "Languages", ["csharp"], ["migration", "sign-in", "reports"], null),
            new Skill("Azure SQL", "Data", [], ["migration"], null),
            new Skill("SQL Server", "Data", ["mssql"], ["reports"], null),
            new Skill("OpenID Connect", "Security", ["oidc"], ["sign-in"], "Since 2021."),
            new Skill("Technical leadership", "Leadership", ["tech lead"], ["migration"], null),
            new Skill("Kubernetes", "Platform", [], [], "Used occasionally."),
        ],
    };

    private MatchJobPosting Match(IChatModel model, KnowledgeBase? knowledge = null, RecordSearch? search = null, TimeProvider? time = null, IUsageGuard? guard = null)
    {
        knowledge ??= Knowledge();
        var queries = new RecordQueries(knowledge);
        var related = new RelatedWork(knowledge, queries, model, guard ?? _guard, _options.RelatedWork, onFailure: ex => { lock (_failures) { _failures.Add(ex); } });
        return new MatchJobPosting(queries, guard ?? _guard, _log, new ChatOptions(), _options, time ?? new ManualTime(), search: search, related: related);
    }

    private static JobPosting Paste(params string[] lines) => new("Requirements\n- " + string.Join("\n- ", lines), null, "client-1");

    /// <summary>What the page gets for each line when the model answers with these entries.</summary>
    private async Task<IReadOnlyList<MatchedRequirement>> Answer(string[] lines, params object[] entries) =>
        (await Match(new LineModel(_ => LineModel.Lines(entries))).MatchAsync(Paste(lines))).Requirements;

    private async Task<IReadOnlyList<RelatedRow>?> Rows(string line, object entry) => Assert.Single(await Answer([line], entry)).Related;

    private int NumberOf(string start) => RecordSentences.Of(Knowledge()).Single(s => s.Text.StartsWith(start, StringComparison.Ordinal)).Number;

    // --- What the model is asked ---

    [Fact]
    public async Task The_request_holds_the_record_and_the_requirement_lines_and_nothing_else_of_the_posting()
    {
        var model = new LineModel();

        await Match(model).MatchAsync(new JobPosting(
            """
            Contoso needs a developer
            We make boxes in Seattle.

            Requirements
            - C# and identity management
            - Write to jobs@contoso.example or call 206-555-0142 about the test
            - Kafka

            Benefits
            - Free lunch
            """, null, "client-1"));

        var request = Assert.Single(model.Requests);
        var blocks = Assert.Single(request.Messages).Content.Select(c => Assert.IsType<TextContent>(c).Text).ToList();
        Assert.Equal(3, blocks.Count);
        Assert.Equal(
            """
            # Skills on record
            - "C#", other names: csharp
            - "Azure SQL"
            - "SQL Server", other names: mssql
            - "OpenID Connect", other names: oidc. Note: Since 2021.
            - "Technical leadership", other names: tech lead
            - "Kubernetes". No project shows it. Note: Used occasionally.

            """.ReplaceLineEndings("\n"), blocks[0]);
        Assert.Equal(
            """
            # Roles and projects on record

            ## Role contoso: Senior Developer and Technical Lead, Contoso Ltd., 2018-04 to now
            1. Backend developer, then technical lead, on a multi-tenant order management SaaS.
            2. Set technical direction for a team of five.
            ### Project: Order platform migration
            3. Moved the order domain to Azure SQL over six months while customers kept using the product.
            4. The order domain lived in a shared database.
            5. Released in stages behind feature flags, so each step could be rolled back
            6. .NET services read from both stores during the move.
            ### Project: Multi-tenant sign-in
            7. Added single sign-on for each customer.
            8. Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.

            ## Role fabrikam: Developer, Fabrikam, Inc., 2015-06 to 2018-03
            9. Built internal reporting tools.
            ### Project: Reporting API
            10. Built a REST API that replaced hand-run SQL reports.
            11. Wrote parameterised SQL Server queries.

            """.ReplaceLineEndings("\n"), blocks[1]);
        Assert.Equal(
            """
            # Lines of the posting
            1. C# and identity management [on the page already: C#]
            2. Write to [email] or call [phone] about the test [on the page already: none]
            3. Kafka [on the page already: none]

            """.ReplaceLineEndings("\n"), blocks[2]);
        Assert.Equal("relate_lines", Assert.Single(request.Tools).Name);
        Assert.Contains("the record of one person, Jordan Sample.", request.Instructions);
        Assert.Contains(RelatedWorkText.Rules, request.Instructions);
    }

    [Fact]
    public async Task Only_a_line_that_was_taken_for_a_requirement_goes_out()
    {
        // The reader takes a company name in a bare list, and pay among the bullets, for requirements. The contact line it skips.
        var model = new LineModel();
        var match = Match(model);

        var bare = await match.MatchAsync(new JobPosting("Northwind Traders\nC#\nKafka\nTerraform\nApply at jobs@northwind.example", null, "client-1"));
        var pay = await match.MatchAsync(Paste("C#", "$100,000 to $120,000 a year", "Kafka"));

        Assert.Equal(["Apply at jobs@northwind.example"], bare.Skipped);
        Assert.Equal(bare.Requirements.Select(r => r.Text), model.LinesOf(0));
        Assert.Equal(pay.Requirements.Select(r => r.Text), model.LinesOf(1));
        Assert.All(model.Requests, r => Assert.DoesNotContain("Apply at", LineModel.TextOf(r)));
    }

    [Fact]
    public async Task A_call_has_its_own_output_limit_and_asks_for_no_cache()
    {
        var model = new LineModel();
        _options.RelatedWork.MaxOutputTokens = 6000;

        await Match(model).MatchAsync(Paste("Kafka"));

        var request = Assert.Single(model.Requests);
        Assert.Equal((6000, false), (request.MaxOutputTokens, request.Cache));

        // The reservation counts with that limit too, not with the model's own.
        Assert.InRange(Assert.Single(_guard.Reservations), 6000 + LineModel.TextOf(request).Length, 6000 + LineModel.TextOf(request).Length + 6000);
    }

    // --- What reaches the page ---

    [Fact]
    public async Task A_related_skill_comes_with_the_sentence_and_the_project_it_comes_from()
    {
        var line = "C# and identity management";

        var row = Assert.Single((await Rows(line, new { line = 1, related = new[] { "OpenID Connect" }, related_sentence = 8, related_starts = "Implemented OpenID Connect sign-in" }))!);

        Assert.Equal(RelatedLink.Related, row.Link);
        Assert.Equal(["OpenID Connect"], row.Skills);
        Assert.Equal("Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.", row.Quote);
        AssertSources(row, ("project-sign-in", "Multi-tenant sign-in", ["OpenID Connect"]));
        Assert.Equal([new SkillNote("OpenID Connect", "Since 2021.")], row.Notes);
    }

    [Fact]
    public async Task A_skill_without_a_project_comes_with_its_note_alone()
    {
        var row = Assert.Single((await Rows("Nomad for container orchestration", new { line = 1, closest = new[] { "Kubernetes" } }))!);

        Assert.Equal((RelatedLink.Closest, (string?)null), (row.Link, row.Quote));
        Assert.Empty(row.Sources);
        Assert.Equal([new SkillNote("Kubernetes", "Used occasionally.")], row.Notes);
    }

    [Theory]
    [InlineData(5, "Released in stages behind", "Released in stages behind feature flags, so each step could be rolled back", "project-migration", "Order platform migration")]
    [InlineData(6, ".NET services read from", ".NET services read from both stores during the move.", "project-migration", "Order platform migration")]
    [InlineData(1, "Backend developer, then technical", "Backend developer, then technical lead, on a multi-tenant order management SaaS.", "role-contoso", "Contoso Ltd.")]
    public async Task A_sentence_can_stand_without_a_skill(int number, string starts, string quote, string anchor, string title)
    {
        var row = Assert.Single((await Rows("Gradual releases", new { line = 1, related_sentence = number, related_starts = starts }))!);

        Assert.Empty(row.Skills);
        Assert.Equal(quote, row.Quote);
        AssertSources(row, (anchor, title, []));
    }

    [Fact]
    public async Task A_sentence_from_other_work_than_the_skills_gets_a_row_of_its_own()
    {
        var rows = (await Rows("Guiding others", new { line = 1, related = new[] { "Technical leadership" }, related_sentence = 2, related_starts = "Set technical direction for" }))!;

        Assert.Equal(2, rows.Count);
        Assert.Equal(["Technical leadership"], rows[0].Skills);
        Assert.Null(rows[0].Quote);
        AssertSources(rows[0], ("project-migration", "Order platform migration", ["Technical leadership"]));
        Assert.Empty(rows[1].Skills);
        Assert.Equal("Set technical direction for a team of five.", rows[1].Quote);
        AssertSources(rows[1], ("role-contoso", "Contoso Ltd.", []));
    }

    [Fact]
    public async Task The_sentences_project_comes_first_and_then_the_others_that_show_the_skill()
    {
        var row = Assert.Single((await Rows("Coding in Java", new { line = 1, closest = new[] { "C#" }, closest_sentence = 10, closest_starts = "Built a REST API" }))!);

        Assert.Equal("Built a REST API that replaced hand-run SQL reports.", row.Quote);
        AssertSources(row, ("project-reports", "Reporting API", ["C#"]), ("project-migration", "Order platform migration", ["C#"]), ("project-sign-in", "Multi-tenant sign-in", ["C#"]));
    }

    [Fact]
    public async Task A_project_in_view_on_the_line_is_there_again_only_for_the_sentence_or_a_skill_that_has_no_other()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills.Where(s => s.Name is not ("SQL Server" or "Azure SQL")),
                new Skill("SQL Server", "Data", [], ["migration", "reports"], null),
                new Skill("Azure SQL", "Data", [], ["migration"], null),
            ],
        };
        async Task<RelatedRow> RowOf(object entry) =>
            Assert.Single(Assert.Single((await Match(new LineModel(_ => LineModel.Lines(entry)), knowledge).MatchAsync(Paste("Tech lead for a data team"))).Requirements).Related!);

        // The line shows the migration already, for technical leadership.
        AssertSources(await RowOf(new { line = 1, related = new[] { "SQL Server" } }), ("project-reports", "Reporting API", ["SQL Server"]));
        AssertSources(await RowOf(new { line = 1, related = new[] { "Azure SQL" } }), ("project-migration", "Order platform migration", ["Azure SQL"]));
        AssertSources(
            await RowOf(new { line = 1, related = new[] { "SQL Server" }, related_sentence = 3, related_starts = "Moved the order domain" }),
            ("project-migration", "Order platform migration", ["SQL Server"]), ("project-reports", "Reporting API", ["SQL Server"]));
    }

    [Fact]
    public async Task A_project_behind_the_more_button_can_come_again()
    {
        var knowledge = Knowledge();
        var more = Enumerable.Range(1, 4).Select(i => new Project($"p{i}", $"Project {i}", "contoso", new MonthYear(2024, i), null, ["C#"], "Some work.", "More work.")).ToList();
        knowledge = knowledge with
        {
            Projects = [.. knowledge.Projects, .. more],
            Skills = [.. knowledge.Skills.Select(s => s.Name switch
            {
                "C#" => s with { EvidenceProjectIds = [.. s.EvidenceProjectIds, .. more.Select(p => p.Id)] },
                "OpenID Connect" => s with { EvidenceProjectIds = ["sign-in", "p4"] },
                _ => s,
            })],
        };

        var line = Assert.Single((await Match(new LineModel(_ => LineModel.Lines(new { line = 1, related = new[] { "OpenID Connect" } })), knowledge).MatchAsync(Paste("C# and identity management"))).Requirements);

        Assert.Equal(["Project 4", "Project 3", "Project 2"], line.Projects.Take(3).Select(p => p.Title));
        AssertSources(Assert.Single(line.Related!), ("project-sign-in", "Multi-tenant sign-in", ["OpenID Connect"]));
    }

    [Theory]
    [InlineData(new[] { "a", "a", "a" }, 3)]
    [InlineData(new[] { "a", "a", "a", "a" }, 4)]
    [InlineData(new[] { "a", "a", "a", "a", "a" }, 3)]
    [InlineData(new[] { "a", "b", "c", "d", "a", "a" }, 4)]
    [InlineData(new[] { "a", "b", "c", "d", "a" }, 5)]
    [InlineData(new[] { "ab", "a", "b", "a", "b" }, 3)]
    [InlineData(new string[0], 0)]
    public void Knows_how_many_projects_the_page_has_in_view(string[] skillsOfEach, int inView)
    {
        // The same as in the page's own tests: three, more when it takes more to show every skill, and never "1 more".
        var projects = skillsOfEach.Select((skills, i) => new ShowingProject($"p{i}", $"Project {i}", [.. skills.Select(s => $"{s}")])).ToList();

        Assert.Equal(inView, MatchedRequirement.ProjectsInView(projects));
    }

    [Fact]
    public async Task A_fourth_project_that_is_in_view_does_not_come_again()
    {
        var knowledge = Knowledge();
        var more = Enumerable.Range(1, 4).Select(i => new Project($"p{i}", $"Project {i}", "contoso", new MonthYear(2024, i), null, ["C#"], "Some work.", "More work.")).ToList();
        knowledge = knowledge with
        {
            Projects = [.. knowledge.Projects, .. more],
            Skills = [.. knowledge.Skills.Select(s => s.Name switch
            {
                "C#" => s with { EvidenceProjectIds = [.. more.Select(p => p.Id)] },
                "OpenID Connect" => s with { EvidenceProjectIds = ["sign-in", "p1"] },
                _ => s,
            })],
        };

        var line = Assert.Single((await Match(new LineModel(_ => LineModel.Lines(new { line = 1, related = new[] { "OpenID Connect" } })), knowledge).MatchAsync(Paste("C# and identity management"))).Requirements);

        Assert.Equal(["Project 4", "Project 3", "Project 2", "Project 1"], line.Projects.Select(p => p.Title));
        AssertSources(Assert.Single(line.Related!), ("project-sign-in", "Multi-tenant sign-in", ["OpenID Connect"]));
    }

    [Theory]
    [InlineData("5+ yrs of backend work", true)]
    [InlineData("Ten years in software", true)]
    [InlineData("At least three (3) years with C#", true)]
    [InlineData("2-3 years' experience", true)]
    [InlineData("10-plus years of leading teams", true)]
    [InlineData("3 to 5 years", true)]
    [InlineData("Minimum of 5yrs", true)]
    [InlineData("7+ YOE", true)]
    [InlineData("5 years+ in backend development", true)]
    [InlineData("5 yrs+ in backend development", true)]
    [InlineData("5years+ in backend development", true)]
    [InlineData("+5 years in backend development", true)]
    [InlineData("5 + years in backend development", true)]
    [InlineData("Five years+ of C#", true)]
    [InlineData("Over a decade of backend work", true)]
    [InlineData("A full decade in software", true)]
    [InlineData("Decades of leading teams", true)]
    [InlineData("Replacing a decade old system", false)]
    [InlineData("Several years of support work", true)]
    [InlineData("Years of experience with databases", true)]
    [InlineData("At least one year of on-call work", true)]
    [InlineData("A year or more in retail", false)]
    [InlineData("Closing the books at the end of the fiscal year", false)]
    [InlineData("Travel four times a year", false)]
    [InlineData("Year-round availability", false)]
    [InlineData("Budgets for 2024 and next year", false)]
    [InlineData("Backend work", false)]
    public void Knows_a_line_that_asks_for_years(string line, bool asks)
    {
        Assert.Equal(asks, RelatedPicks.AsksForYears(line));
    }

    [Fact]
    public async Task A_role_comes_with_its_dates_only_for_a_line_that_asks_for_years_and_never_with_its_title()
    {
        var lines = await Answer(
            ["5+ yrs of backend work", "Reports for the fiscal year", "3 years of reporting"],
            new { line = 1, roles = new[] { "contoso" } },
            new { line = 2, roles = new[] { "contoso" } },
            new { line = 3, roles = new[] { "fabrikam" } });

        var row = Assert.Single(lines[0].Related!);
        Assert.Equal((null, 0), (row.Quote, row.Skills.Count));
        AssertSources(row, ("role-contoso", "Contoso Ltd., 2018 to now", []));
        Assert.Empty(lines[1].Related!);
        AssertSources(Assert.Single(lines[2].Related!), ("role-fabrikam", "Fabrikam, Inc., 2015 to 2018", []));
        Assert.All(lines.SelectMany(l => l.Related!).SelectMany(r => r.Sources), s => Assert.DoesNotContain("Developer", s.Title));
    }

    [Fact]
    public async Task All_of_the_jobs_behind_a_line_about_years_come_in_one_row_with_the_latest_first()
    {
        // The latest job alone beside "ten years" would make the person look less experienced than the record does.
        var rows = await Rows("10 years in software", new { line = 1, roles = new[] { "fabrikam", "northwind", "contoso", "fabrikam" } });

        AssertSources(Assert.Single(rows!), ("role-contoso", "Contoso Ltd., 2018 to now", []), ("role-fabrikam", "Fabrikam, Inc., 2015 to 2018", []));
    }

    [Fact]
    public void At_most_the_latest_three_jobs_are_shown_for_a_line()
    {
        var knowledge = Knowledge() with
        {
            Roles = [.. Enumerable.Range(1, 4).Select(i => new Role($"job-{i}", "Contoso Ltd.", "Developer", new MonthYear(2020 - i, 1), null, null, "Built things.", []))],
        };
        var line = new AskedLine("10 years in software", new RecordQueries(knowledge).MatchLine("10 years in software"));

        var picks = new RelatedPicks(knowledge, []).Read(LineModel.Lines(new { line = 1, roles = new[] { "job-4", "job-3", "job-2", "job-1" } }), [line]);

        Assert.Equal(["job-1", "job-2", "job-3"], Assert.Single(picks)!.Roles.Select(r => r.Id));
    }

    [Fact]
    public async Task A_roles_dates_never_come_with_something_else_that_was_picked()
    {
        // Beside "Technical leadership", "2018 to now" would claim more years as a lead than the record does.
        var lines = await Answer(
            ["10 years in software, some as a lead", "5 years of guiding others", "4 years with Okta"],
            new { line = 1, roles = new[] { "contoso" }, related_sentence = 1, related_starts = "Backend developer, then technical" },
            new { line = 2, roles = new[] { "contoso" }, related = new[] { "Technical leadership" } },
            new { line = 3, roles = new[] { "contoso" }, closest = new[] { "OpenID Connect" } });

        AssertSources(Assert.Single(lines[0].Related!), ("role-contoso", "Contoso Ltd.", []));
        Assert.Equal(["Technical leadership"], Assert.Single(lines[1].Related!).Skills);
        Assert.Equal(["OpenID Connect"], Assert.Single(lines[2].Related!).Skills);
        Assert.DoesNotContain(lines.SelectMany(l => l.Related!).SelectMany(r => r.Sources), s => s.Title.Contains("2018", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_closest_projects_come_first_in_a_related_row_too()
    {
        var knowledge = Knowledge();
        var search = new RecordSearch(knowledge, new TopicEmbedder("report"));

        var line = Assert.Single((await Match(new LineModel(_ => LineModel.Lines(new { line = 1, closest = new[] { "C#" } })), search: search).MatchAsync(Paste("Java for reports"))).Requirements);

        Assert.Equal("Reporting API", Assert.Single(line.Related!).Sources[0].Title);
    }

    // --- What doesn't ---

    [Fact]
    public async Task Names_and_numbers_that_are_not_on_record_are_dropped()
    {
        var rows = await Rows("Kafka", new
        {
            line = 1,
            related = new[] { "Kafka", "Event streaming" },
            related_sentence = 99,
            related_starts = "Ran a Kafka cluster",
            closest = new[] { "RabbitMQ" },
            closest_sentence = 0,
            roles = new[] { "northwind" },
        });

        Assert.Empty(rows!);
    }

    [Fact]
    public async Task A_skill_is_found_by_its_other_names_and_with_more_copied_than_its_name()
    {
        var row = Assert.Single((await Rows("Identity management", new { line = 1, related = new[] { "\"oidc\"", "Kubernetes (No project shows it)" } }))!);

        Assert.Equal(["OpenID Connect", "Kubernetes"], row.Skills);
    }

    [Fact]
    public async Task A_skill_that_the_line_matches_already_is_dropped()
    {
        var row = Assert.Single((await Rows("C# and identity management", new { line = 1, related = new[] { "C#", "csharp", "OpenID Connect", "Kubernetes" }, closest = new[] { "C#" } }))!);

        Assert.Equal(["OpenID Connect", "Kubernetes"], row.Skills);
    }

    [Fact]
    public async Task The_request_names_the_matched_words_when_a_skill_matched_by_an_alias()
    {
        var model = new LineModel();

        await Match(model).MatchAsync(Paste("Operate RabbitMQ oidc queues", "C# and csharp"));

        var asked = Assert.IsType<TextContent>(Assert.Single(Assert.Single(model.Requests).Messages).Content[2]).Text;
        Assert.Contains("1. Operate RabbitMQ oidc queues [on the page already: OpenID Connect (from \"oidc\")]", asked);
        Assert.Contains("2. C# and csharp [on the page already: C#]", asked);
    }

    [Fact]
    public async Task A_matched_skill_flagged_in_only_closest_moves_from_found_to_closest()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("Azure Service Bus", "Messaging", ["message queues"], ["migration"], null),
            ],
        };
        var model = new LineModel(_ => LineModel.Lines(new
        {
            line = 1,
            only_closest = new[] { "Azure Service Bus" },
            closest_sentence = 3,
            closest_starts = "Moved the order domain",
        }));

        var result = await Match(model, knowledge).MatchAsync(Paste("Operate RabbitMQ message queues"));
        var line = Assert.Single(result.Requirements);

        Assert.Empty(line.Places);
        Assert.Empty(line.Projects);
        var row = Assert.Single(line.Related!);
        Assert.Equal(RelatedLink.Closest, row.Link);
        Assert.Equal(["Azure Service Bus"], row.Skills);
        Assert.Equal("Moved the order domain to Azure SQL over six months while customers kept using the product.", row.Quote);
        AssertSources(row, ("project-migration", "Order platform migration", ["Azure Service Bus"]));

        var turn = Assert.Single(_log.Conversations[result.ConversationId!.Value].Turns);
        Assert.Null(turn.HistoryNote);
        Assert.Contains("Related on record\n- Operate RabbitMQ message queues\n  Closest on record, picked by AI: Azure Service Bus: Order platform migration", turn.Answer);
    }

    [Fact]
    public async Task Only_closest_demotes_only_the_flagged_skill_and_keeps_other_matched_skills_found()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Projects =
            [
                .. knowledge.Projects,
                new Project("web", "Storefront", "contoso", new MonthYear(2022, 1), new MonthYear(2022, 6), ["React"], "Built pages.", "Shared React components."),
            ],
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frameworks", [], ["web", "sign-in"], "Web components."),
            ],
        };
        var model = new LineModel(_ => LineModel.Lines(new { line = 1, only_closest = new[] { "React" } }));

        var result = await Match(model, knowledge).MatchAsync(Paste("C# and React Native"));
        var line = Assert.Single(result.Requirements);

        Assert.Equal(["C#"], line.Places.Select(p => p.Skill));
        Assert.DoesNotContain(line.Projects, p => p.Id == "web");
        Assert.All(line.Projects, p => Assert.Equal(["C#"], p.Skills));
        var row = Assert.Single(line.Related!);
        Assert.Equal(RelatedLink.Closest, row.Link);
        Assert.Equal(["React"], row.Skills);
        AssertSources(row, ("project-web", "Storefront", ["React"]));
        Assert.Equal([new SkillNote("React", "Web components.")], row.Notes);
        Assert.Equal("Skills on record that the posting names: C#.", Assert.Single(_log.Conversations[result.ConversationId!.Value].Turns).HistoryNote);
    }

    [Fact]
    public async Task Moving_a_matched_skill_to_closest_keeps_remaining_skills_in_the_lines_order()
    {
        var knowledge = Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new Skill("React", "Frameworks", [], ["migration"], null),
            ],
        };
        var model = new LineModel(_ => LineModel.Lines(new { line = 1, only_closest = new[] { "React" } }));

        // Azure SQL appears before C# on the line, though C# appears before Azure SQL in the record.
        var line = Assert.Single((await Match(model, knowledge).MatchAsync(Paste("Azure SQL, C# and React Native"))).Requirements);

        Assert.Equal(["Azure SQL", "C#"], line.Projects.Single(p => p.Id == "migration").Skills);
    }

    [Fact]
    public async Task Only_closest_ignores_skills_that_the_line_did_not_match_and_combines_with_closest()
    {
        var lines = await Answer(
            ["C# and Java with Okta"],
            new { line = 1, only_closest = new[] { "C#", "SQL Server" }, closest = new[] { "OpenID Connect" } });

        var line = Assert.Single(lines);
        Assert.Empty(line.Places);
        var row = Assert.Single(line.Related!);
        Assert.Equal(RelatedLink.Closest, row.Link);
        Assert.Equal(["C#", "OpenID Connect"], row.Skills);
    }

    [Fact]
    public async Task Malformed_only_closest_leaves_the_line_unread_and_keeps_its_word_matches()
    {
        var line = Assert.Single(await Answer(["C#"], new { line = 1, only_closest = 5 }));

        Assert.Null(line.Related);
        Assert.Equal(["C#"], line.Places.Select(p => p.Skill));
    }

    [Fact]
    public async Task What_is_named_both_ways_is_only_close()
    {
        var row = Assert.Single((await Rows("Sign-in", new
        {
            line = 1,
            related = new[] { "OpenID Connect" },
            related_sentence = 8,
            closest = new[] { "OpenID Connect" },
            closest_sentence = 8,
        }))!);

        Assert.Equal(RelatedLink.Closest, row.Link);
        Assert.NotNull(row.Quote);
    }

    [Fact]
    public async Task No_more_than_two_skills_of_a_kind_are_shown()
    {
        var rows = (await Rows("All of it", new { line = 1, related = new[] { "C#", "Azure SQL", "SQL Server" }, closest = new[] { "SQL Server", "OpenID Connect", "Kubernetes" } }))!;

        Assert.Equal([["C#", "Azure SQL"], ["SQL Server", "OpenID Connect"]], rows.Select(r => r.Skills));
    }

    [Theory]
    // The words decide, and marks and case don't count.
    [InlineData(7, "Implemented OpenID Connect sign-in", "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.")]
    [InlineData(null, "\"implemented openid connect sign-in...\"", "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.")]
    [InlineData(8, null, "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.")]
    // Two sentences start with "Built", and none with the words in the other two.
    [InlineData(8, "Built", null)]
    [InlineData(9, "Built", "Built internal reporting tools.")]
    [InlineData(8, "Implemented SAML sign-in", null)]
    [InlineData(8, "Impl", null)]
    [InlineData(null, null, null)]
    public async Task A_sentences_first_words_decide_over_its_number(int? number, string? starts, string? quote)
    {
        var rows = (await Rows("Sign-in", new { line = 1, related_sentence = number, related_starts = starts }))!;

        Assert.Equal(quote is null ? [] : [quote], rows.Select(r => r.Quote));
    }

    [Fact]
    public async Task Each_pick_stays_with_its_own_line_whatever_the_order_of_the_answer()
    {
        var lines = await Answer(
            ["Identity management", "Gradual releases", "Kafka"],
            new { line = 2, related_sentence = 5, related_starts = "Released in stages behind" },
            new { line = 7, related = new[] { "C#" } },
            new { line = 0, related = new[] { "C#" } },
            new { line = "1", related = new[] { "OpenID Connect" }, related_sentence = "8", related_starts = "Implemented OpenID Connect sign-in" },
            new { line = 2, related = new[] { "Kubernetes" } },
            new { line = 3 },
            new { related = new[] { "C#" } });

        Assert.Equal("Multi-tenant sign-in", Assert.Single(lines[0].Related!).Sources[0].Title);
        Assert.StartsWith("Implemented OpenID Connect", lines[0].Related![0].Quote);
        Assert.Equal("Order platform migration", Assert.Single(lines[1].Related!).Sources[0].Title);
        Assert.StartsWith("Released in stages", lines[1].Related![0].Quote);
        Assert.Empty(lines[2].Related!);
    }

    [Fact]
    public async Task Nothing_found_and_not_looked_at_are_told_apart()
    {
        var lines = await Answer(["Kafka", "Terraform", "Go"], new { line = 2 }, new { line = 3, related = 5 });

        Assert.Null(lines[0].Related);
        Assert.Empty(lines[1].Related!);

        // A part that can't be read was meant to say something.
        Assert.Null(lines[2].Related);
    }

    public static TheoryData<string> UnusableAnswers => ["cut off", "refused", "words", "another tool", "no list", "broken list", "one of two broken"];

    [Theory]
    [MemberData(nameof(UnusableAnswers))]
    public async Task An_answer_that_cannot_be_trusted_counts_as_none(string kind)
    {
        var good = LineModel.Lines(new { line = 1, related = new[] { "C#" } }, new { line = 2 });
        ChatModelReply Tool(string name, object arguments) => ScriptedModel.Calls(("1", name, arguments));
        var reply = kind switch
        {
            "cut off" => good with { StopReason = ChatStopReason.TooLong },
            "refused" => good with { StopReason = ChatStopReason.Refused },
            "words" => ScriptedModel.Say("Jordan has done a lot with C#."),
            "another tool" => Tool("find_evidence", new { lines = new[] { new { line = 1 } } }),
            "no list" => Tool("relate_lines", new { line = 1 }),
            "broken list" => Tool("relate_lines", new { lines = "[{\"line\": 1" }),
            _ => ScriptedModel.Calls(("1", "relate_lines", new { lines = new[] { new { line = 1 } } }), ("2", "relate_lines", new { lines = 5 })),
        };

        var result = await Match(new LineModel(_ => reply)).MatchAsync(Paste("Java", "Kafka"));

        Assert.Equal(JobMatchOutcome.Matched, result.Outcome);
        Assert.All(result.Requirements, r => Assert.Null(r.Related));
        Assert.Empty(_failures);
    }

    [Fact]
    public async Task A_list_sent_as_text_or_in_two_calls_can_be_read()
    {
        var reply = ScriptedModel.Calls(
            ("1", "relate_lines", new { lines = JsonSerializer.Serialize(new[] { new { line = 1, related = "C#" } }) }),
            ("2", "relate_lines", new { lines = new[] { new { line = 2 } } }));

        var lines = (await Match(new LineModel(_ => reply)).MatchAsync(Paste("Java", "Kafka"))).Requirements;

        Assert.Equal(["C#"], Assert.Single(lines[0].Related!).Skills);
        Assert.Empty(lines[1].Related!);
    }

    [Fact]
    public async Task Everything_shown_is_word_for_word_on_the_record()
    {
        // Every sentence and skill there is, each picked for a line of its own.
        var knowledge = Knowledge();
        var sentences = RecordSentences.Of(knowledge);
        var entries = sentences.Select((s, i) => (object)new { line = i % 10 + 1, closest = new[] { knowledge.Skills[i % knowledge.Skills.Count].Name }, closest_sentence = s.Number, closest_starts = string.Join(' ', s.Text.Split(' ').Take(4)) }).ToList();
        var projects = knowledge.Projects.ToDictionary(p => RecordAnchors.Project(p.Id));
        var roles = knowledge.Roles.ToDictionary(r => RecordAnchors.Role(r.Id));
        var plain = projects.ToDictionary(p => p.Key, p => $"{p.Value.Summary} {string.Join(' ', p.Value.Story.Replace("**", "").Replace("[", "").Replace("](https://example.com/move)", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");

        foreach (var ten in entries.Chunk(10))
        {
            var rows = (await Answer([.. ten.Select((_, i) => $"Tool {i}")], ten)).SelectMany(l => l.Related ?? []).ToList();

            Assert.NotEmpty(rows);
            Assert.All(rows.Where(r => r.Quote is not null), r => Assert.Contains(r.Quote!, plain.GetValueOrDefault(r.Sources[0].Anchor) ?? roles[r.Sources[0].Anchor].Summary));
            Assert.All(rows.SelectMany(r => r.Sources).Where(s => s.Kind == ChatSourceKind.Project), s => Assert.All(s.Skills, k => Assert.Contains(k, projects[s.Anchor].Skills)));
        }
    }

    // --- Long postings, the time limit and the budget ---

    [Theory]
    [InlineData(1, new[] { 1 })]
    [InlineData(10, new[] { 10 })]
    [InlineData(11, new[] { 6, 5 })]
    [InlineData(25, new[] { 9, 8, 8 })]
    [InlineData(60, new[] { 10, 10, 10, 10, 10, 10 })]
    public async Task A_long_posting_goes_out_in_calls_of_at_most_ten_lines(int lines, int[] calls)
    {
        var model = new LineModel(r => LineModel.Lines([.. Enumerable.Range(1, LineModel.LinesOf(r).Count).Select(i => new { line = i, related = new[] { "C#" } })]));

        var result = await Match(model).MatchAsync(Paste([.. Enumerable.Range(1, lines).Select(i => $"Tool {i}")]));

        Assert.Equal(calls, model.Requests.Select(r => LineModel.LinesOf(r).Count).OrderDescending());
        Assert.Equal(Enumerable.Range(1, lines).Select(i => $"Tool {i}").Order(), model.Requests.SelectMany(LineModel.LinesOf).Order());
        Assert.Equal(lines, result.Requirements.Count(r => r.Related is { Count: 1 }));
        Assert.Equal(calls.Length, _guard.SettleCalls);
        Assert.All(_guard.ReservedFor, r => Assert.Equal(UsageKind.Posting, r.Kind));
    }

    [Fact]
    public async Task When_one_call_fails_only_its_lines_go_without()
    {
        var model = new LineModel(r => LineModel.LinesOf(r).Contains("Tool 25") ? throw new InvalidOperationException("Broken.") : LineModel.Nothing(r));

        var result = await Match(model).MatchAsync(Paste([.. Enumerable.Range(1, 60).Select(i => $"Tool {i}")]));

        Assert.Equal(Enumerable.Range(21, 10).Select(i => $"Tool {i}"), result.Requirements.Where(r => r.Related is null).Select(r => r.Text));
        Assert.Equal("Broken.", Assert.Single(_failures).Message);
        Assert.Equal(6, _guard.SettleCalls);
    }

    [Fact]
    public async Task When_the_time_is_up_the_answers_that_are_back_count()
    {
        var time = new ManualTime();
        var model = new LineModel { NeverAnswers = "Tool 60" };

        var matching = Match(model, time: time).MatchAsync(Paste([.. Enumerable.Range(1, 60).Select(i => $"Tool {i}")]));
        Assert.Equal(6, model.Requests.Count);
        time.Advance(TimeSpan.FromSeconds(19));
        await Task.Delay(50);
        Assert.False(matching.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        var result = await matching.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(Enumerable.Range(51, 10).Select(i => $"Tool {i}"), result.Requirements.Where(r => r.Related is null).Select(r => r.Text));

        // The provider may still bill the sixth call, so it is charged in full.
        await model.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await _guard.Settled(6);
        Assert.Equal(_guard.Reservations.Max(), _guard.Recorded.InputTokens - (5 * 100));
        Assert.Empty(_failures);
    }

    [Fact]
    public async Task The_time_runs_from_when_the_posting_came_in()
    {
        var time = new ManualTime();
        var guard = new SlowGuard(_guard);
        var model = new LineModel();

        // The first check takes all of the time, so no call is made, and nothing is charged for one.
        var matching = Match(model, time: time, guard: guard).MatchAsync(Paste("Kafka"));
        time.Advance(TimeSpan.FromSeconds(20));
        guard.Checking.SetResult();
        var result = await matching.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(Assert.Single(result.Requirements).Related);
        Assert.Empty(model.Requests);
        Assert.Empty(_guard.Reservations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_that_hangs_holds_up_the_result(bool isStore)
    {
        // Neither a model that ignores that it is stopped, nor a store that doesn't get done with a call that was answered.
        var time = new ManualTime();
        var guard = new SlowGuard(_guard) { NeverSettles = isStore };
        guard.Checking.SetResult();
        var model = new LineModel { NeverAnswers = isStore ? null : "Kafka", IgnoresStop = true };

        var matching = Match(model, time: time, guard: guard).MatchAsync(Paste("Kafka"));
        time.Advance(TimeSpan.FromSeconds(20));
        var result = await matching.WaitAsync(TimeSpan.FromSeconds(10));

        // The answer that is back counts, although its tokens aren't settled yet.
        Assert.Equal(isStore ? [] : null, Assert.Single(result.Requirements).Related);
    }

    [Fact]
    public async Task Calls_that_do_not_fit_in_the_budget_leave_their_lines_out()
    {
        _guard.CallsAllowed = 2;

        var result = await Match(new LineModel()).MatchAsync(Paste([.. Enumerable.Range(1, 60).Select(i => $"Tool {i}")]));

        Assert.Equal(20, result.Requirements.Count(r => r.Related is not null));
    }

    [Theory]
    [InlineData("fails")]
    [InlineData("refused")]
    [InlineData("out of budget")]
    [InlineData("late")]
    public async Task Without_an_answer_the_result_is_the_same_as_with_matching_words_only(string how)
    {
        var posting = Paste("C# and identity management", "Kubernetes", "Kafka");
        var queries = new RecordQueries(Knowledge());
        var expected = (await new MatchJobPosting(queries, _guard, _log, new ChatOptions(), _options, new ManualTime()).MatchAsync(posting)).Requirements;
        var time = new ManualTime();
        var model = new LineModel(_ => how == "fails" ? throw new HttpRequestException("Down.") : ScriptedModel.Say("No.") with { StopReason = ChatStopReason.Refused })
        {
            NeverAnswers = how == "late" ? "Kafka" : null,
        };
        _guard.CallsAllowed = how == "out of budget" ? 0 : null;

        var matching = Match(model, time: time).MatchAsync(posting);
        if (how == "late")
        {
            time.Advance(TimeSpan.FromSeconds(20));
        }

        var result = await matching.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(result.Requirements));
        Assert.All(result.Requirements, r => Assert.Null(r.Related));

        var answers = _log.Conversations.Values.Select(c => Assert.Single(c.Turns).Answer).ToList();
        Assert.Equal(2, answers.Count);
        Assert.Equal(answers[0], answers[1]);
        Assert.DoesNotContain("AI", answers[1]);
    }

    [Fact]
    public async Task A_visitor_who_leaves_stops_the_calls()
    {
        using var left = new CancellationTokenSource();
        var model = new LineModel { NeverAnswers = "Kafka" };

        var matching = Match(model).MatchAsync(Paste("Kafka"), left.Token);
        await left.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => matching.WaitAsync(TimeSpan.FromSeconds(10)));
        await model.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_log.Conversations);
    }

    // --- The log, the chat and the telemetry ---

    [Fact]
    public async Task The_log_marks_what_AI_picked()
    {
        var model = new LineModel(_ => LineModel.Lines(
            new { line = 1, related = new[] { "OpenID Connect" }, related_sentence = 8, related_starts = "Implemented OpenID Connect sign-in" },
            new { line = 2, closest = new[] { "Kubernetes" } },
            new { line = 3 },
            new { line = 4, roles = new[] { "contoso" } },
            new { line = 5, closest = new[] { "C#" }, closest_sentence = 10, closest_starts = "Built a REST API" }));

        var result = await Match(model).MatchAsync(Paste("C# and identity management", "Nomad", "Kafka", "5+ years in software", "Java", "Terraform"));

        var turn = Assert.Single(_log.Conversations[result.ConversationId!.Value].Turns);
        Assert.Equal(
            """
            Found on record
            - C# and identity management
              C#: Order platform migration; Multi-tenant sign-in; Reporting API
              Related, picked by AI: OpenID Connect: Multi-tenant sign-in
                "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping."

            Related on record
            - Nomad
              Closest on record, picked by AI: Kubernetes: listed, with no project to show it
            - 5+ years in software
              Related, picked by AI: Contoso Ltd., 2018 to now
            - Java
              Closest on record, picked by AI: C#: Reporting API; Order platform migration; Multi-tenant sign-in
                "Built a REST API that replaced hand-run SQL reports." (Reporting API)

            Worth asking about
            - Kafka
            - Terraform
              AI didn't get to this line
            """.ReplaceLineEndings("\n"),
            turn.Answer);

        // A pick is no evidence, so the chat doesn't hear of it.
        Assert.Equal("Skills on record that the posting names: C#.", turn.HistoryNote);
    }

    [Fact]
    public async Task Telemetry_gets_counts_and_no_text()
    {
        var activities = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "OnRecord",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);
        using var parent = new Activity("test").Start();
        var model = new LineModel(r => LineModel.LinesOf(r).Contains("Tool 11")
            ? throw new InvalidOperationException("Broken.")
            : LineModel.Lines(new { line = 1, related = new[] { "OpenID Connect" } }, new { line = 2 }));

        await Match(model).MatchAsync(Paste([.. Enumerable.Range(1, 11).Select(i => $"Tool {i}")]));

        var tags = activities.Single(a => a.TraceId == parent.TraceId && a.OperationName == "job.match").TagObjects.ToDictionary(t => t.Key, t => t.Value);
        Assert.Equal(2, tags["onrecord.match.related.calls"]);
        Assert.Equal(2, tags["onrecord.match.related.calls_made"]);
        Assert.Equal(2, tags["onrecord.match.related.lines_read"]);
        Assert.Equal(1, tags["onrecord.match.related.lines_found"]);
        Assert.DoesNotContain(activities.Where(a => a.TraceId == parent.TraceId).SelectMany(a => a.TagObjects), t => $"{t.Value}".Contains("Tool ") || $"{t.Value}".Contains("OpenID"));
    }

    [Theory]
    [InlineData(0, 8000, "Chat:Match:RelatedWork:TimeLimitSeconds")]
    [InlineData(601, 8000, "Chat:Match:RelatedWork:TimeLimitSeconds")]
    [InlineData(20, 0, "Chat:Match:RelatedWork:MaxOutputTokens")]
    public void Settings_out_of_range_are_refused(int seconds, int tokens, string setting)
    {
        (_options.RelatedWork.TimeLimitSeconds, _options.RelatedWork.MaxOutputTokens) = (seconds, tokens);

        Assert.Contains(setting, Assert.Throws<ArgumentOutOfRangeException>(_options.Validate).Message);
    }

    private static void AssertSources(RelatedRow row, params (string Anchor, string Title, string[] Skills)[] expected)
    {
        Assert.Equal(expected.Select(e => (e.Anchor, e.Title)), row.Sources.Select(s => (s.Anchor, s.Title)));
        Assert.Equal(expected.Select(e => e.Skills), row.Sources.Select(s => s.Skills));
    }

    /// <summary>Texts with the word are close to each other.</summary>
    private sealed class TopicEmbedder(string topic) : ITextEmbedder
    {
        public int MaxTokens => 100;

        public int CountTokens(string text) => text.Split(' ').Length;

        public float[] Embed(string text) => text.Contains(topic, StringComparison.OrdinalIgnoreCase) ? [1, 0] : [0, 0];
    }

    /// <summary>A guard whose first check waits, and that can hang when a call is settled.</summary>
    private sealed class SlowGuard(FakeGuard inner) : IUsageGuard
    {
        public TaskCompletionSource Checking { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool NeverSettles { get; init; }

        public async Task<UsageDecision> CheckAsync(UsageRequest request, CancellationToken cancellationToken = default)
        {
            await Checking.Task;
            return await inner.CheckAsync(request, cancellationToken);
        }

        public Task<UsageReservation?> ReserveAsync(UsageRequest request, long tokens, CancellationToken cancellationToken = default) =>
            inner.ReserveAsync(request, tokens, cancellationToken);

        public Task SettleAsync(UsageReservation reservation, ChatUsage actual, CancellationToken cancellationToken = default) =>
            NeverSettles ? new TaskCompletionSource().Task : inner.SettleAsync(reservation, actual, cancellationToken);
    }
}
