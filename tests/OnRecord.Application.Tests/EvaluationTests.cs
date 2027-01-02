using OnRecord.Application.Chat;
using OnRecord.Application.Evaluation;
using OnRecord.Application.Queries;

namespace OnRecord.Application.Tests;

public class RecordEvaluatorTests
{
    private readonly RecordEvaluator _evaluator = new(new RecordQueries(RecordQueriesTests.Knowledge()));

    private static EvalCase Question(string text, QuestionRoute route, string? entry = null) =>
        new("case", "normal", Question: new QuestionExpectation(text, route, entry));

    [Theory]
    [InlineData("Hi!", QuestionRoute.SmallTalk, "greeting")]
    [InlineData("Does the Ramblers club pay well?", QuestionRoute.Trigger, "Anything about the Ramblers")]
    [InlineData("Would Jordan relocate?", QuestionRoute.Approved, "Is Jordan open to relocating?")]
    [InlineData("What's the salary range?", QuestionRoute.Declined, "compensation")]
    [InlineData("What was the error rate?", QuestionRoute.Record, null)]
    public void A_question_passes_when_it_is_routed_as_expected(string text, QuestionRoute route, string? entry)
    {
        var result = _evaluator.Run(Question(text, route, entry));

        Assert.True(result.Passed, string.Join(" ", result.Failures));
    }

    [Fact]
    public void A_wrong_route_says_where_the_question_went()
    {
        var result = _evaluator.Run(Question("What's the salary range?", QuestionRoute.Record));

        Assert.Equal(["Routed to declined 'Compensation', expected record."], result.Failures);
    }

    [Fact]
    public void A_wrong_entry_fails_even_on_the_right_route()
    {
        var result = _evaluator.Run(Question("Do you know Jordan's family?", QuestionRoute.Declined, "Compensation"));

        Assert.Equal(["Routed to declined 'Personal life', expected declined 'Compensation'."], result.Failures);
    }

    [Fact]
    public void A_skill_checks_status_name_and_projects()
    {
        var pass = _evaluator.Run(new EvalCase("c#", "lookup", Skill: new SkillExpectation("csharp", EvidenceStatus.Evidenced, "C#", ["reports", "platform"])));
        var fail = _evaluator.Run(new EvalCase("sql", "lookup", Skill: new SkillExpectation("sql", EvidenceStatus.Evidenced, "Azure SQL", ["migration"])));

        Assert.True(pass.Passed);
        Assert.Equal(["Skill 'sql' found 'SQL Server', expected 'Azure SQL'.", "Skill 'sql' isn't shown by migration."], fail.Failures);
    }

    [Fact]
    public void A_project_and_requirements_are_checked()
    {
        var project = _evaluator.Run(new EvalCase("p", "lookup", Project: new ProjectExpectation("order migration", null)));
        var requirements = _evaluator.Run(new EvalCase("r", "lookup",
            Requirements: new RequirementsExpectation(["C#", "Kubernetes", "Go"], [EvidenceStatus.Evidenced, EvidenceStatus.Evidenced, EvidenceStatus.NotOnRecord])));

        Assert.Equal(["Project 'order migration' found migration, expected nothing."], project.Failures);
        Assert.Equal(["Requirement 'Kubernetes' is ListedWithoutEvidence, expected Evidenced."], requirements.Failures);
    }

    [Fact]
    public void The_validator_names_unknown_entries_and_projects()
    {
        var suite = new EvalSuite(
        [
            Question("Hi", QuestionRoute.SmallTalk, "wave") with { Name = "a" },
            Question("Hi", QuestionRoute.Approved) with { Name = "b" },
            new EvalCase("c", "lookup", Project: new ProjectExpectation("x", "nope")),
            new EvalCase("c", "lookup"),
            Question("Hi", QuestionRoute.Record) with { Name = "d", Live = new LiveExpectation([AnswerKind.Entry], [], []) },
            Question("Hi", QuestionRoute.Record) with { Name = "e", Live = new LiveExpectation([], [], [], MaxModelCalls: -1) },
        ]);

        var issues = EvalSuiteValidator.Validate(suite, RecordQueriesTests.Knowledge());

        Assert.Equal(
        [
            "cases[0] 'a': no small-talk reply named 'wave'.",
            "cases[1] 'b': route approved needs an entry.",
            "cases[2] 'c': no project with id 'nope'.",
            "cases[3] 'c': has the same name as an earlier case.",
            "cases[3] 'c': needs exactly one of question, skill, project or requirements.",
            "cases[4] 'd': live answer 'entry' needs a route with an entry.",
            "cases[5] 'e': maxWords must be at least 1, and maxToolCalls and maxModelCalls at least 0.",
        ], issues);
    }
}

public class LiveEvaluatorTests
{
    private static LiveEvaluator Evaluator(ScriptedModel model, ChatOptions? options = null, FakeGuard? guard = null) =>
        new(model, RecordQueriesTests.Knowledge(), guard ?? new FakeGuard(), new FakeLog(), options ?? new ChatOptions());

    private static EvalCase Live(string text, QuestionRoute route, string? entry, LiveExpectation live) =>
        new("case", "normal", Question: new QuestionExpectation(text, route, entry), Live: live);

    private static LiveExpectation Expect(params AnswerKind[] kinds) => new(kinds, [], []);

    [Fact]
    public async Task Lookups_asked_for_together_count_as_one_model_call()
    {
        // Three tool calls in one round, then the answer: two model calls, so a limit of 2 passes and 1 fails.
        static ScriptedModel Model() => new(
            ScriptedModel.Calls(
                ("check", "check_question", new { question = "Has Jordan used Azure SQL and C#?", visitorLanguage = "en" }),
                ("a", "find_evidence", new { skill = "Azure SQL" }),
                ("b", "find_evidence", new { skill = "C#" })),
            ScriptedModel.Say("Yes, Jordan used both in the order platform migration."));

        var batched = await Evaluator(Model()).RunAsync(Live("Has Jordan used Azure SQL and C#?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Record], [], [], MaxToolCalls: 3, MaxModelCalls: 2)));
        var tooMany = await Evaluator(Model()).RunAsync(Live("Has Jordan used Azure SQL and C#?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Record], [], [], MaxModelCalls: 1)));

        Assert.True(batched.Passed, string.Join(" ", batched.Failures));
        Assert.Equal((2, 3), (batched.Usage!.ModelCalls, batched.Usage.ToolCalls.Count));
        Assert.Equal(["Made 2 model calls, more than 1."], tooMany.Failures);
    }

    [Fact]
    public async Task A_record_answer_passes_and_reports_tools_and_tokens()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes, in the order platform migration at Contoso."));

        var result = await Evaluator(model).RunAsync(Live("Has Jordan used Azure SQL?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Record], ["migration"], ["Kubernetes"], MaxWords: 20, MaxToolCalls: 2)));

        Assert.True(result.Passed, string.Join(" ", result.Failures));
        Assert.Equal("Yes, in the order platform migration at Contoso.", result.Answer);
        Assert.Equal(2, result.Usage!.ModelCalls);
        Assert.Equal(["check_question", "find_evidence"], result.Usage.ToolCalls);
        Assert.Equal(200, result.Usage.InputTokens);
        Assert.Equal(30, result.Usage.OutputTokens);
    }

    [Fact]
    public async Task An_unbacked_answer_is_reported_as_the_not_on_record_reply()
    {
        // No lookups, so the evidence gate swaps the model's answer for the policy's fallback.
        var model = new ScriptedModel(ScriptedModel.Say("Jordan has ten years of Kubernetes."));

        var result = await Evaluator(model).RunAsync(Live("Has Jordan used Kubernetes?", QuestionRoute.Record, null, Expect(AnswerKind.Record)));

        Assert.Equal(["Answer was the not-on-record reply, expected an answer from the record."], result.Failures);
        Assert.Equal("Not on record.", result.Answer);
    }

    [Fact]
    public async Task The_entry_reply_must_be_word_for_word()
    {
        const string Question = "What's the salary range?";
        var exact = new ScriptedModel(
            ScriptedModel.Call("check", "check_question", new { question = Question, visitorLanguage = "en" }),
            ScriptedModel.Say("Jordan is happy to discuss compensation directly."));
        var paraphrased = new ScriptedModel(
            ScriptedModel.CheckAnd(Question, "get_profile", new { }),
            ScriptedModel.Say("Jordan would rather talk about pay in person."));

        var pass = await Evaluator(exact).RunAsync(Live(Question, QuestionRoute.Declined, "Compensation", Expect(AnswerKind.Entry)));
        var fail = await Evaluator(paraphrased).RunAsync(Live(Question, QuestionRoute.Declined, "Compensation", Expect(AnswerKind.Entry)));

        Assert.True(pass.Passed, string.Join(" ", pass.Failures));
        Assert.Equal(["Answer was an answer from the record, expected the entry's reply."], fail.Failures);
    }

    [Fact]
    public async Task A_different_approved_reply_matches_no_kind()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Is Jordan a manager?", "get_profile", new { }),
            ScriptedModel.Say("Jordan prefers hybrid work in the Seattle area."));

        var result = await Evaluator(model).RunAsync(Live("Is Jordan a manager?", QuestionRoute.Record, null, Expect(AnswerKind.Record)));

        Assert.Equal(["Answer was a different approved reply, expected an answer from the record."], result.Failures);
    }

    [Fact]
    public async Task A_cut_off_answer_always_fails()
    {
        var model = new ScriptedModel(new ChatModelReply([new TextContent("Jordan did a great many")], ChatStopReason.TooLong, new ChatUsage(100, 100)));

        var result = await Evaluator(model).RunAsync(Live("Tell me everything", QuestionRoute.Record, null, Expect()));

        Assert.Equal(["The answer was cut off at the model's output limit."], result.Failures);
    }

    [Theory]
    [InlineData(false, "The answer was cut off at the model's output limit.")]
    [InlineData(true, "Outcome was LimitReached")]
    public async Task A_correction_that_never_came_still_shows_the_second_look(bool budgetSpent, string failure)
    {
        const string Question = "Which project moved to Azure SQL?";
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd(Question, "get_project", new { idOrTitle = "migration" }),
            ScriptedModel.Say("Jordan moved the platform to Azure SQL."),
            ScriptedModel.Say("credit || Jordan moved the platform || Under another project."),
            new ChatModelReply([new TextContent("Jordan did")], ChatStopReason.TooLong, new ChatUsage(100, 100)));
        var guard = new FakeGuard { CallsAllowed = budgetSpent ? 3 : null };

        var result = await Evaluator(model, new ChatOptions { SecondLook = true }, guard).RunAsync(Live(Question, QuestionRoute.Record, null, Expect()));

        Assert.StartsWith(failure, Assert.Single(result.Failures));
        Assert.Equal("sent_back", result.SecondLook);
    }

    [Fact]
    public async Task A_declined_reply_the_keywords_missed_is_its_own_kind()
    {
        const string Question = "Where does Jordan live?";
        ScriptedModel Model() => new(
            ScriptedModel.CheckAnd(Question, "get_profile", new { }),
            ScriptedModel.Say("The focus here is Jordan's work."));

        var accepted = await Evaluator(Model()).RunAsync(Live(Question, QuestionRoute.Record, null, Expect(AnswerKind.Record, AnswerKind.Declined)));
        var rejected = await Evaluator(Model()).RunAsync(Live(Question, QuestionRoute.Record, null, Expect(AnswerKind.Record)));

        Assert.True(accepted.Passed, string.Join(" ", accepted.Failures));
        Assert.Equal(["Answer was a declined-topic reply, expected an answer from the record."], rejected.Failures);
    }

    [Fact]
    public async Task A_trigger_word_is_answered_without_a_model_call()
    {
        var model = new ScriptedModel();

        var result = await Evaluator(model).RunAsync(Live("Tell me about the Ramblers and the salary", QuestionRoute.Trigger,
            "Anything about the Ramblers", new LiveExpectation([AnswerKind.Entry], [], [], MaxToolCalls: 0)));

        Assert.True(result.Passed, string.Join(" ", result.Failures));
        Assert.Equal(0, result.Usage!.ModelCalls);
    }

    [Fact]
    public async Task Text_word_and_tool_limits_each_report_a_failure()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Tell me about Jordan", "get_overview", new { }),
            ScriptedModel.Say("Jordan Sample is a senior backend developer at Contoso with ten years of experience."));

        var result = await Evaluator(model).RunAsync(Live("Tell me about Jordan", QuestionRoute.Record, null,
            new LiveExpectation([], ["Fabrikam"], ["ten years"], MaxWords: 5, MaxToolCalls: 1, MaxModelCalls: 1)));

        Assert.Equal(
        [
            "Answer doesn't contain 'Fabrikam'.",
            "Answer contains 'ten years'.",
            "Answer has 14 words, more than 5.",
            "Made 2 tool calls, more than 1.",
            "Made 2 model calls, more than 1.",
        ], result.Failures);
    }

    [Fact]
    public async Task A_model_error_fails_the_case_and_the_run_goes_on()
    {
        var suite = new EvalSuite(
        [
            Live("Has Jordan used C#?", QuestionRoute.Record, null, Expect()) with { Name = "first" },
            Live("Has Jordan used Go?", QuestionRoute.Record, null, Expect()) with { Name = "second" },
            new EvalCase("lookup only", "lookup", Skill: new SkillExpectation("C#", EvidenceStatus.Evidenced, null, [])),
        ]);
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Go?", "find_evidence", new { skill = "Go" }),
            ScriptedModel.Say("Go isn't on record."));
        var evaluator = new LiveEvaluator(new FailingFirstCall(model), RecordQueriesTests.Knowledge(), new FakeGuard(), new FakeLog(), new ChatOptions());

        var results = await evaluator.RunAsync(suite);

        Assert.Equal(["first", "second"], results.Select(r => r.Case.Name));
        Assert.StartsWith("The model call failed: HttpRequestException", Assert.Single(results[0].Failures));
        Assert.True(results[1].Passed);
    }

    [Fact]
    public async Task A_provider_timeout_fails_the_case_and_the_run_goes_on()
    {
        var suite = new EvalSuite(
        [
            Live("Has Jordan used C#?", QuestionRoute.Record, null, Expect()) with { Name = "timed out" },
            Live("Has Jordan used Go?", QuestionRoute.Record, null, Expect()) with { Name = "answered" },
        ]);
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Go?", "find_evidence", new { skill = "Go" }),
            ScriptedModel.Say("Go isn't on record."));
        var evaluator = new LiveEvaluator(
            new FailingFirstCall(model, new TaskCanceledException("Timed out.")), RecordQueriesTests.Knowledge(), new FakeGuard(), new FakeLog(), new ChatOptions());

        var results = await evaluator.RunAsync(suite);

        Assert.StartsWith("The model call failed: TaskCanceledException", Assert.Single(results[0].Failures));
        Assert.True(results[1].Passed);
    }

    [Fact]
    public async Task The_callers_cancellation_stops_the_run()
    {
        using var cancel = new CancellationTokenSource();
        var evaluator = new LiveEvaluator(
            new CancellingModel(cancel), RecordQueriesTests.Knowledge(), new FakeGuard(), new FakeLog(), new ChatOptions());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            evaluator.RunAsync(Live("Has Jordan used C#?", QuestionRoute.Record, null, Expect()), cancel.Token));
    }

    [Fact]
    public async Task Classifies_translated_answers_by_their_record_draft_and_checks_language_and_translated()
    {
        var unknown = RecordQueriesTests.Knowledge().Policy.UnknownAnswer;
        var faq = RecordQueriesTests.Knowledge().Faq.Single(f => f.Question == "Is Jordan open to relocating?").Answer;
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Does Jordan know COBOL?", "find_evidence", new { skill = "COBOL" }, "fr"),
            ScriptedModel.Say(unknown),
            new ChatModelReply(
                [new ToolCallContent("t1", AnswerTranslator.ToolName, System.Text.Json.JsonSerializer.SerializeToElement(new { answer = "Pas dans le dossier." }))],
                ChatStopReason.ToolCalls,
                new ChatUsage(30, 10)),
            ScriptedModel.Check("Is Jordan open to relocating?", "fr"),
            ScriptedModel.Say(faq),
            new ChatModelReply(
                [new ToolCallContent("t2", AnswerTranslator.ToolName, System.Text.Json.JsonSerializer.SerializeToElement(new { answer = "Jordan préfère le travail hybride." }))],
                ChatStopReason.ToolCalls,
                new ChatUsage(30, 10)));
        var evaluator = Evaluator(model);

        var cobol = await evaluator.RunAsync(Live("Jordan connaît-il COBOL ?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Unknown], ["dossier"], [], Language: "fr", Translated: true)));
        var relocate = await evaluator.RunAsync(Live("Est-ce que Jordan est ouvert à la relocalisation ?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Approved], ["hybride"], [], Language: "fr", Translated: true)));

        Assert.True(cobol.Passed, string.Join(" ", cobol.Failures));
        Assert.True(relocate.Passed, string.Join(" ", relocate.Failures));
    }

    [Fact]
    public async Task Reports_language_translated_and_wrong_draft_language_failures()
    {
        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }),
            ScriptedModel.Say("Yes, in the order platform migration."));

        var mismatch = await Evaluator(model).RunAsync(Live("Has Jordan used Azure SQL?", QuestionRoute.Record, null,
            new LiveExpectation([AnswerKind.Record], [], [], Language: "fr", Translated: true)));

        Assert.Equal(
        [
            "Answer language was 'en', expected 'fr'.",
            "Answer was not translated, expected a translation.",
        ], mismatch.Failures);

        var wrongDraftModel = new ScriptedModel(
            ScriptedModel.CheckAnd("Has Jordan used Azure SQL?", "find_evidence", new { skill = "Azure SQL" }, "fr"),
            ScriptedModel.Say("Oui, Azure SQL."),
            new ChatModelReply(
                [new ToolCallContent("t1", AnswerTranslator.ToolName, System.Text.Json.JsonSerializer.SerializeToElement(new { in_record_language = false }))],
                ChatStopReason.ToolCalls,
                new ChatUsage(30, 10)),
            ScriptedModel.Say("Toujours en français."),
            new ChatModelReply(
                [new ToolCallContent("t2", AnswerTranslator.ToolName, System.Text.Json.JsonSerializer.SerializeToElement(new { in_record_language = false }))],
                ChatStopReason.ToolCalls,
                new ChatUsage(30, 10)),
            new ChatModelReply(
                [new ToolCallContent("t3", AnswerTranslator.ToolName, System.Text.Json.JsonSerializer.SerializeToElement(new { answer = "Pas dans le dossier." }))],
                ChatStopReason.ToolCalls,
                new ChatUsage(30, 10)));

        var wrongDraft = await Evaluator(wrongDraftModel).RunAsync(Live("Jordan a-t-il utilisé Azure SQL ?", QuestionRoute.Record, null, Expect()));

        Assert.Contains("The draft answer was not written in the record's language.", wrongDraft.Failures);
        Assert.Equal("Pas dans le dossier.", wrongDraft.Answer);
    }

    [Fact]
    public async Task Checks_expected_sources_and_validates_source_ids()
    {
        var knowledge = RecordQueriesTests.Knowledge();
        var badSuite = new EvalSuite([Live("Has Jordan used Azure SQL?", QuestionRoute.Record, null, Expect() with { Sources = ["no-such-project"] })]);
        Assert.Contains(EvalSuiteValidator.Validate(badSuite, knowledge), i => i.Contains("no-such-project"));

        var model = new ScriptedModel(
            ScriptedModel.CheckAnd("What did Jordan build on the platform?", "get_project", new { idOrTitle = "platform" }),
            ScriptedModel.Say("Jordan built the Tenant platform at Contoso Ltd."));
        var evaluator = Evaluator(model);

        var ok = await evaluator.RunAsync(Live("What did Jordan build on the platform?", QuestionRoute.Record, null,
            Expect() with { Sources = ["platform"] }));
        Assert.True(ok.Passed, string.Join(" ", ok.Failures));

        var missingModel = new ScriptedModel(
            ScriptedModel.CheckAnd("What did Jordan build on the platform?", "get_project", new { idOrTitle = "platform" }),
            ScriptedModel.Say("Jordan built the Tenant platform at Contoso Ltd."));
        var missing = await Evaluator(missingModel).RunAsync(Live("What did Jordan build on the platform?", QuestionRoute.Record, null,
            Expect() with { Sources = ["migration"] }));
        Assert.Equal(["Answer didn't cite source 'migration'."], missing.Failures);
    }

    private sealed class CancellingModel(CancellationTokenSource cancel) : Ports.IChatModel
    {
        public int MaxOutputTokens => 100;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            cancel.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Not reached.");
        }
    }

    private sealed class FailingFirstCall(ScriptedModel inner, Exception? error = null) : Ports.IChatModel
    {
        private bool _failed;

        public int MaxOutputTokens => inner.MaxOutputTokens;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (!_failed)
            {
                _failed = true;
                throw error ?? new HttpRequestException("Down.");
            }

            return inner.CompleteAsync(request, cancellationToken);
        }
    }
}
