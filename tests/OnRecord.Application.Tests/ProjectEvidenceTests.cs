using OnRecord.Application.Chat;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.Application.Tests;

/// <summary>A claim about a project needs a lookup that returned that project, not just any lookup (#139).</summary>
public class ProjectEvidenceTests
{
    private const string Question = "How was the invoice printing problem fixed?";
    private const string Claim = "Jordan added a Greek fallback font, so customer names stopped printing as empty boxes.";
    private const string NotOnRecord = "Not on record.";

    private readonly ChatOptions _options = new();

    private static KnowledgeBase Knowledge()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        return knowledge with
        {
            Roles = [.. knowledge.Roles.Select(r => r with
            {
                ProjectIds = [.. r.ProjectIds, r.Id == "fabrikam" ? "invoice-rendering" : "parcel-reconciliation"],
            })],
            Projects =
            [
                .. knowledge.Projects,
                new Project("invoice-rendering", "Invoice rendering", "fabrikam", new MonthYear(2017, 3), new MonthYear(2017, 9), ["C#"],
                    "Rebuilt how invoices are printed.",
                    "Some customer names printed as empty boxes. Jordan traced it to a missing typeface and added a Greek fallback font."),
                new Project("parcel-reconciliation", "Parcel reconciliation", "contoso", new MonthYear(2019, 1), new MonthYear(2019, 6), ["C#"],
                    "Matched courier scans with orders every night.",
                    "Jordan wrote a scheduled job that compared courier scans with shipped orders and listed the differences for the warehouse."),
            ],
        };
    }

    private async Task<(ChatAnswer Answer, ScriptedModel Model)> Ask(string question, params ChatModelReply[] replies)
    {
        var knowledge = Knowledge();
        var model = new ScriptedModel(replies);
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), new FakeGuard(), new FakeLog(), knowledge, _options);
        return (await chat.AskAsync(new VisitorQuestion(question, null, "client-1")), model);
    }

    private static ChatModelReply Open(string project) => ScriptedModel.CheckAnd(Question, "get_project", new { idOrTitle = project });

    [Fact]
    public async Task A_claim_with_no_lookup_gets_the_fallback()
    {
        var (answer, _) = await Ask(Question, ScriptedModel.Call("check", "check_question", new { question = Question, visitorLanguage = "en" }), ScriptedModel.Say(Claim));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task A_claim_from_the_project_it_describes_is_shown_with_its_link()
    {
        var (answer, model) = await Ask(Question, Open("invoice-rendering"), ScriptedModel.Say(Claim));

        Assert.Equal(Claim, answer.Answer);
        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));
        Assert.Equal(2, model.Requests.Count);
    }

    [Theory]
    [InlineData("parcel-reconciliation")] // an unrelated project
    [InlineData("no-such-project")]
    public async Task A_claim_about_a_project_no_lookup_returned_never_reaches_the_visitor(string opened)
    {
        var (answer, model) = await Ask(Question, Open(opened), ScriptedModel.Say(Claim), ScriptedModel.Say(Claim));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Empty(answer.Sources);
        Assert.Equal(3, model.Requests.Count); // sent back once, not again and again
    }

    [Theory]
    [InlineData("parcel-reconciliation")]
    [InlineData("no-such-project")]
    public async Task The_model_can_look_up_the_missing_project_and_answer_from_it(string opened)
    {
        const string final = "The boxes came from a missing typeface. Jordan added a Greek fallback font.";
        var (answer, model) = await Ask(
            Question,
            Open(opened),
            ScriptedModel.Say(Claim),
            ScriptedModel.Call("again", "get_project", new { idOrTitle = "invoice-rendering" }),
            ScriptedModel.Say(final));

        Assert.Equal(final, answer.Answer);
        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));

        // The engine names the project to look up and gives away none of its facts.
        var note = Assert.IsType<TextContent>(Assert.Single(model.Requests[2].Messages[^1].Content)).Text;
        Assert.Contains("invoice-rendering", note);
        Assert.DoesNotContain("font", note, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Greek", note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sending_an_answer_back_stays_within_the_round_limit()
    {
        _options.MaxToolRounds = 2;

        var (answer, model) = await Ask(Question, Open("parcel-reconciliation"), ScriptedModel.Say(Claim));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task Sends_an_answer_back_only_when_rounds_are_left_to_look_up_and_answer()
    {
        _options.MaxToolRounds = 3;

        var (answer, model) = await Ask(Question, Open("parcel-reconciliation"), ScriptedModel.Say(Claim));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal(2, model.Requests.Count);
    }

    [Theory]
    [InlineData("Kubernetes", "Kafka")]
    [InlineData("Kubernetes", "Greek fallback font")]
    [InlineData("Kubernetes with a Greek fallback font", "Kafka")]
    public async Task Words_the_model_put_in_a_lookup_are_not_evidence(string first, string second)
    {
        const string text = "Jordan added a Greek fallback font.";
        var (answer, _) = await Ask(
            Question,
            ScriptedModel.CheckAnd(Question, "match_requirements", new { requirements = new[] { first, second } }),
            ScriptedModel.Say(text),
            ScriptedModel.Say(text));

        Assert.Equal(NotOnRecord, answer.Answer);
    }

    [Theory]
    [InlineData("", "invoice-rendering", true)]
    [InlineData("", "parcel-reconciliation", false)]
    [InlineData(" in Parcel reconciliation", "parcel-reconciliation", false)] // the visitor names the wrong project
    public async Task A_yes_that_repeats_the_question_needs_the_project_it_is_about(string where, string opened, bool shown)
    {
        var question = $"Did Jordan add a Greek fallback font for customer names{where}?";
        var text = $"Yes, Jordan added a Greek fallback font for customer names{where}.";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = opened }),
            ScriptedModel.Say(text),
            ScriptedModel.Say(text));

        Assert.Equal(shown ? text : NotOnRecord, answer.Answer);
        Assert.Equal(shown ? ["project-invoice-rendering"] : [], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task A_correction_of_the_question_is_shown_once_its_project_is_looked_up()
    {
        const string question = "Did Jordan add a Greek fallback font for customer names in Parcel reconciliation?";
        const string text = "No, that wasn't part of Parcel reconciliation. Jordan added the Greek fallback font in Invoice rendering.";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "parcel-reconciliation" }),
            ScriptedModel.Say("No, Parcel reconciliation had no Greek fallback font for customer names."),
            ScriptedModel.Call("again", "get_project", new { idOrTitle = "invoice-rendering" }),
            ScriptedModel.Say(text));

        Assert.Equal(text, answer.Answer);
        Assert.Contains("project-invoice-rendering", answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("Yes. Jordan added a Greek fallback font for customer names in Parcel reconciliation.", false)]
    [InlineData("No. Jordan added a Greek fallback font for customer names in Invoice rendering.", true)]
    [InlineData("Parcel reconciliation didn't need a Greek fallback font for customer names.", true)]
    [InlineData("The Greek fallback font for customer names wasn't part of Parcel reconciliation.", true)]
    [InlineData("Unlike Parcel reconciliation, the invoice work added a Greek fallback font for customer names.", true)]
    [InlineData("In Parcel reconciliation, Jordan added a Greek fallback font so customer names printed without empty boxes.", false)]
    [InlineData("Without a rewrite, Jordan added a Greek fallback font for customer names in Parcel reconciliation.", false)]
    [InlineData("In Invoice rendering, Jordan added a Greek fallback font so customer names printed without empty boxes.", true)]
    [InlineData("The Greek fallback font for customer names was in Invoice rendering, and Parcel reconciliation came later.", true)]
    public async Task Looking_up_both_projects_does_not_back_a_fact_credited_to_the_wrong_one(string final, bool shown)
    {
        const string question = "Did Jordan add a Greek fallback font for customer names in Parcel reconciliation?";
        var (answer, model) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "parcel-reconciliation" }),
            ScriptedModel.Say("Yes. Jordan added a Greek fallback font for customer names in Parcel reconciliation."),
            ScriptedModel.Call("again", "get_project", new { idOrTitle = "invoice-rendering" }),
            ScriptedModel.Say(final));

        Assert.Equal(4, model.Requests.Count);
        Assert.Equal(shown ? final : NotOnRecord, answer.Answer);
    }

    [Theory]
    [InlineData("In Parcel reconciliation, Jordan added a Greek fallback font for customer names, not Invoice rendering.", false)]
    [InlineData("Unlike Invoice rendering, Parcel reconciliation added a Greek fallback font for customer names.", false)]
    [InlineData("In Invoice rendering, Jordan added a Greek fallback font for customer names, not Parcel reconciliation.", true)]
    [InlineData("Unlike Parcel reconciliation, Invoice rendering added a Greek fallback font for customer names.", true)]
    public async Task Naming_the_right_project_only_to_rule_it_out_does_not_back_the_wrong_one(string text, bool shown)
    {
        var (answer, _) = await Ask(
            Question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question = Question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say(text),
            ScriptedModel.Say(text));

        Assert.Equal(shown ? text : NotOnRecord, answer.Answer);
    }

    [Theory]
    [InlineData(false, true, "In Parcel reconciliation, Jordan added a Greek fallback font for customer names.", false)]
    [InlineData(true, true, "In Parcel reconciliation, Jordan added a Greek fallback font for customer names.", false)]
    [InlineData(true, false, "In Parcel reconciliation, Jordan rebuilt how invoices are printed.", false)]
    [InlineData(false, true, "In Invoice rendering, Jordan added a Greek fallback font for customer names.", true)]
    [InlineData(true, true, "In Invoice rendering, Jordan added a Greek fallback font for customer names.", true)]
    [InlineData(true, false, "In Invoice rendering, Jordan rebuilt how invoices are printed.", true)]
    public async Task The_project_an_answer_credits_is_checked_whichever_lookup_returned_it(
        bool listed, bool openedInvoice, string text, bool shown)
    {
        List<(string, string, object)> calls = [("check", "check_question", new { question = Question, visitorLanguage = "en" })];
        if (listed)
        {
            calls.Add(("list", "list_experience", new { }));
        }

        if (openedInvoice)
        {
            calls.Add(("open", "get_project", new { idOrTitle = "invoice-rendering" }));
        }

        var (answer, _) = await Ask(Question, ScriptedModel.Calls([.. calls]), ScriptedModel.Say(text), ScriptedModel.Say(text));

        Assert.Equal(shown ? text : NotOnRecord, answer.Answer);
        Assert.Equal(shown ? ["project-invoice-rendering"] : [], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Crediting_the_right_project_needs_only_one_more_round()
    {
        _options.MaxToolRounds = 3;
        const string final = "Jordan added the Greek fallback font in Invoice rendering.";
        var (answer, _) = await Ask(
            Question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question = Question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say("Jordan added a Greek fallback font in Parcel reconciliation."),
            ScriptedModel.Say(final));

        Assert.Equal(final, answer.Answer);
    }

    [Fact]
    public async Task The_model_can_credit_the_right_project_after_opening_both()
    {
        const string final = "Jordan added the Greek fallback font in Invoice rendering.";
        var (answer, model) = await Ask(
            Question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question = Question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say("Jordan added a Greek fallback font in Parcel reconciliation."),
            ScriptedModel.Say(final));

        Assert.Equal(final, answer.Answer);
        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));

        var note = Assert.IsType<TextContent>(Assert.Single(model.Requests[2].Messages[^1].Content)).Text;
        Assert.Contains("invoice-rendering", note);
        Assert.DoesNotContain("font", note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_correction_that_describes_no_other_project_is_shown_as_it_is()
    {
        const string question = "Did Jordan build Parcel reconciliation with Kafka?";
        const string text = "Not with Kafka. Parcel reconciliation was a scheduled job that compared courier scans with shipped orders.";
        var (answer, model) = await Ask(
            question, ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "parcel-reconciliation" }), ScriptedModel.Say(text));

        Assert.Equal(text, answer.Answer);
        Assert.Equal(2, model.Requests.Count);
    }

    [Theory]
    [InlineData("C#.")]
    [InlineData("Jordan used C# for it.")]
    public async Task A_skill_name_too_short_to_compare_as_a_word_still_links_its_project(string text)
    {
        const string question = "Which language did Jordan use for invoice rendering?";
        var (answer, _) = await Ask(
            question, ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "invoice-rendering" }), ScriptedModel.Say(text));

        Assert.Equal(text, answer.Answer);
        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task A_skill_two_opened_projects_share_does_not_link_the_one_the_answer_does_not_use()
    {
        const string text = "Jordan added a Greek fallback font in C#, so customer names stopped printing as empty boxes.";
        var (answer, _) = await Ask(
            Question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question = Question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say(text));

        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Links_only_the_opened_project_the_answer_uses()
    {
        var (answer, _) = await Ask(
            Question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question = Question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say(Claim));

        Assert.Equal(Claim, answer.Answer);
        Assert.Equal(["project-invoice-rendering"], answer.Sources.Select(s => s.Anchor));
    }

    [Fact]
    public async Task Links_both_opened_projects_when_the_answer_uses_both()
    {
        const string question = "Which bugs and batch jobs has Jordan handled?";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "parcel-reconciliation" }),
                ("two", "get_project", new { idOrTitle = "invoice-rendering" })),
            ScriptedModel.Say("Jordan added a Greek fallback font for customer names, and wrote a nightly comparison of courier scans with shipped orders."));

        Assert.Equal(["project-invoice-rendering", "project-parcel-reconciliation"], answer.Sources.Select(s => s.Anchor).Order());
    }

    [Fact]
    public async Task A_few_words_in_common_with_another_project_do_not_count_against_an_answer()
    {
        // "empty" and "names" are also in the invoice project, but the answer is about the parcel one.
        const string text = "Jordan's scheduled job compared courier scans with shipped orders for the warehouse, and left out empty names.";
        const string question = "What did the nightly job do?";
        var (answer, _) = await Ask(
            question, ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = "parcel-reconciliation" }), ScriptedModel.Say(text));

        Assert.Equal(text, answer.Answer);
        Assert.Equal(["project-parcel-reconciliation"], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("migration", "platform", "Tenant platform.", 3)] // "platform" is in both titles
    [InlineData("migration", "platform", "Jordan used C# on the Tenant platform.", 1)]
    [InlineData("reports", "platform", "C#.", 3)] // both use C#, and the question names one
    [InlineData("reports", "platform", "C#.", 1)]
    [InlineData("platform", "reports", "C#.", 1)]
    public async Task What_two_opened_projects_share_links_only_the_one_the_answer_or_question_names(
        string other, string asked, string text, int maxSources)
    {
        _options.MaxSources = maxSources;
        var title = Knowledge().Projects.Single(p => p.Id == asked).Title;
        var question = $"Which language did Jordan use for {title}?";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = other }),
                ("two", "get_project", new { idOrTitle = asked })),
            ScriptedModel.Say(text));

        Assert.Equal([asked], answer.Sources.Select(s => s.Id));
    }

    [Theory]
    [InlineData("Order platform", 1)] // inside the title the question names
    [InlineData("Order platform redesign", 1)] // shares two of its words
    [InlineData("Order platform redesign", 4)]
    public async Task The_whole_title_in_the_question_wins_over_one_that_overlaps_it(string otherTitle, int maxSources)
    {
        const string question = "Which language did Jordan use for Order platform migration?";
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Projects = [.. knowledge.Projects.Select(p => p.Id == "platform" ? p with { Title = otherTitle } : p)],
        };
        var model = new ScriptedModel(
            ScriptedModel.Calls(
                ("check", "check_question", new { question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "platform" }),
                ("two", "get_project", new { idOrTitle = "migration" })),
            ScriptedModel.Say("C#."));
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), new FakeGuard(), new FakeLog(), knowledge,
            new ChatOptions { MaxSources = maxSources });
        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client-1"));

        Assert.Equal(["migration"], answer.Sources.Select(s => s.Id));
    }

    [Theory]
    [InlineData("find_evidence", "Tenant platform", "Jordan used C# on the Tenant platform.")] // named, but only listed
    [InlineData("get_project", "Web platform migration", "Jordan used C# for the platform migration.")] // named in part
    public async Task A_project_the_answer_names_explains_the_words_an_unused_one_shares(string tool, string title, string text)
    {
        const string question = "Where has Jordan used it?";
        var knowledge = RecordQueriesTests.Knowledge();
        knowledge = knowledge with
        {
            Projects = [.. knowledge.Projects.Select(p => p.Id switch
            {
                "platform" => p with { Title = title },
                "reports" => p with { Title = "Data migration" },
                "migration" => p with { Title = "Office move" },
                _ => p,
            })],
        };
        var model = new ScriptedModel(
            ScriptedModel.Calls(
                ("check", "check_question", new { question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "reports" }),
                ("two", tool, tool == "get_project" ? new { idOrTitle = "platform" } : new { skill = "C#" })),
            ScriptedModel.Say(text));
        var chat = new AnswerVisitorQuestion(
            model, new RecordToolbox(new RecordQueries(knowledge), knowledge), new FakeGuard(), new FakeLog(), knowledge, _options);
        var answer = await chat.AskAsync(new VisitorQuestion(question, null, "client-1"));

        Assert.Equal(["platform"], answer.Sources.Select(s => s.Id));
    }

    [Fact]
    public async Task What_two_opened_projects_share_links_both_when_nothing_tells_them_apart()
    {
        const string question = "Which language does Jordan use most?";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.Calls(
                ("check", "check_question", new { question, visitorLanguage = "en" }),
                ("one", "get_project", new { idOrTitle = "reports" }),
                ("two", "get_project", new { idOrTitle = "platform" })),
            ScriptedModel.Say("C#."));

        Assert.Equal(["platform", "reports"], answer.Sources.Select(s => s.Id).Order());
    }

    [Theory]
    [InlineData("invoice-rendering", true)]
    [InlineData("parcel-reconciliation", false)]
    public async Task A_reworded_claim_needs_the_project_it_came_from(string opened, bool shown)
    {
        const string question = "What fixed missing Greek letters on old printers?";
        const string reworded = "Jordan included a backup typeface in the document so older printers could display the Greek alphabet.";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, "get_project", new { idOrTitle = opened }),
            ScriptedModel.Say(reworded),
            ScriptedModel.Say(reworded));

        Assert.Equal(shown ? reworded : NotOnRecord, answer.Answer);
        Assert.Equal(shown ? ["project-invoice-rendering"] : [], answer.Sources.Select(s => s.Anchor));
    }

    [Theory]
    [InlineData("find_evidence", """{"skill":"Kafka"}""")]
    [InlineData("match_requirements", """{"requirements":["Kafka","Terraform"]}""")]
    [InlineData("get_project", """{"idOrTitle":"Kafka rollout"}""")]
    public async Task A_lookup_that_found_nothing_backs_no_claim(string tool, string arguments)
    {
        const string question = "Has Jordan used Kafka?";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, tool, System.Text.Json.JsonDocument.Parse(arguments).RootElement),
            ScriptedModel.Say("Yes, Jordan ran Kafka for years."));

        Assert.Equal(NotOnRecord, answer.Answer);
    }

    [Fact]
    public async Task The_not_on_record_reply_keeps_its_suggestions_when_nothing_was_found()
    {
        const string question = "Has Jordan used Kafka?";
        var (answer, _) = await Ask(
            question,
            ScriptedModel.CheckAnd(question, "find_evidence", new { skill = "Kafka" }),
            ScriptedModel.Say($"{NotOnRecord}\n>> What has Jordan built with C#?"));

        Assert.Equal(NotOnRecord, answer.Answer);
        Assert.Equal(["What has Jordan built with C#?"], answer.Suggestions);
    }

    [Fact]
    public async Task A_listed_skill_without_a_project_still_backs_its_own_caveat()
    {
        const string text = "Jordan knows Kubernetes, but no project shows it.";
        const string question = "Does Jordan know Kubernetes?";
        var (answer, _) = await Ask(
            question, ScriptedModel.CheckAnd(question, "find_evidence", new { skill = "Kubernetes" }), ScriptedModel.Say(text));

        Assert.Equal(text, answer.Answer);
    }
}
