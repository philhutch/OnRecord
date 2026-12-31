using System.Collections.Concurrent;
using OnRecord.Application.Chat;
using OnRecord.Application.Evaluation;
using OnRecord.Application.JobMatch;
using OnRecord.Application.JobMatch.Related;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;

namespace OnRecord.Application.Tests;

/// <summary>How the evaluation holds the related work on a posting's lines against its cases.</summary>
public class PostingEvaluationTests
{
    private const string FlagSentence = "Released in stages behind feature flags, so each step could be rolled back";
    private readonly PostingScore _score = new(RelatedWorkTests.Knowledge());

    private static readonly EvalPostingLine SignIn = new("Single sign-on with company accounts", EvalLineKind.OtherWords, ["OpenID Connect"])
    {
        AlsoFine = ["C#"],
        Sentences = ["Added single sign-on"],
    };

    private static readonly EvalPostingLine Flags = new("Gradual releases with feature flags", EvalLineKind.Description, []) { Sentences = ["Released in stages"] };

    private static readonly EvalPostingLine Database = new("PostgreSQL or MySQL", EvalLineKind.Similar, ["SQL Server"])
    {
        AlsoRelated = ["Azure SQL"],
        Products = ["PostgreSQL", "MySQL"],
    };

    private static readonly EvalPostingLine French = new("Fluent in French", EvalLineKind.Nothing, []);

    private static readonly EvalPostingLine Years = new("5+ years of development", EvalLineKind.Years, []) { Roles = ["contoso"] };

    private static RelatedRow Row(RelatedLink link, string[] skills, string? quote = null) =>
        new(link, skills, quote, [new RelatedSource(ChatSourceKind.Project, "migration", "Order platform migration", skills)], []);

    private static RelatedRow Role(string id) => new(RelatedLink.Related, [], null, [new RelatedSource(ChatSourceKind.Role, id, id, [])], []);

    [Fact]
    public void Work_in_other_words_passes_with_the_right_skill_either_way()
    {
        Assert.Null(_score.Check(SignIn, [Row(RelatedLink.Related, ["OpenID Connect"])]).Failure);
        Assert.Null(_score.Check(SignIn, [Row(RelatedLink.Closest, ["OpenID Connect"], "Added single sign-on for each customer.")]).Failure);
        Assert.Equal("missed", _score.Check(SignIn, []).Failure);
        Assert.Equal("missed", _score.Check(SignIn, [Row(RelatedLink.Related, ["C#"])]).Failure);
    }

    [Fact]
    public void A_line_that_the_model_did_not_get_to_is_a_miss_of_every_kind()
    {
        foreach (var line in new[] { SignIn, Flags, Database, French, Years })
        {
            var result = _score.Check(line, null);

            Assert.Equal("the chat model didn't get to it", result.Failure);
            Assert.Null(result.Rows);
        }
    }

    [Fact]
    public void Work_in_a_description_passes_with_a_sentence_that_fits()
    {
        Assert.Null(_score.Check(Flags, [Row(RelatedLink.Related, [], FlagSentence)]).Failure);
        Assert.Equal("missed", _score.Check(Flags, [Row(RelatedLink.Related, ["C#"])]).Failure);
        Assert.Equal("the sentence isn't listed as fitting", _score.Check(Flags, [Row(RelatedLink.Related, [], "Built internal reporting tools.")]).Failure);
    }

    [Fact]
    public void A_sentence_fits_when_it_names_the_lines_skill()
    {
        var result = _score.Check(SignIn, [Row(RelatedLink.Related, ["OpenID Connect"], "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.")]);
        var alias = _score.Check(SignIn, [Row(RelatedLink.Related, ["OpenID Connect"], "Used OIDC here.")]);
        var other = _score.Check(SignIn, [Row(RelatedLink.Related, ["OpenID Connect"], "Built internal reporting tools.")]);

        Assert.Null(result.Failure);
        Assert.Null(alias.Failure);
        Assert.Equal("the sentence isn't listed as fitting", other.Failure);
        Assert.Equal(["Built internal reporting tools."], other.Unlisted);
        Assert.Equal(2, other.Shown);
    }

    [Fact]
    public void A_sentence_fit_respects_matchCase_on_the_lines_skill()
    {
        var knowledge = RelatedWorkTests.Knowledge();
        knowledge = knowledge with
        {
            Skills = [.. knowledge.Skills, new OnRecord.Domain.Knowledge.Skill("REST APIs", "Architecture", ["rest api"], ["reports"], null) { MatchCase = ["REST"] }],
        };
        var score = new PostingScore(knowledge);
        var line = new EvalPostingLine("HTTP endpoints for partners", EvalLineKind.OtherWords, ["REST APIs"]);

        Assert.Null(score.Check(line, [Row(RelatedLink.Related, ["REST APIs"], "Built a REST endpoint for partners.")]).Failure);
        Assert.Equal(
            "the sentence isn't listed as fitting",
            score.Check(line, [Row(RelatedLink.Related, ["REST APIs"], "Worked with the rest of the team.")]).Failure);
    }

    [Fact]
    public void Something_similar_passes_as_closest_only()
    {
        var closest = _score.Check(Database, [Row(RelatedLink.Closest, ["SQL Server"])]);
        var related = _score.Check(Database, [Row(RelatedLink.Related, ["SQL Server"])]);
        var allowed = _score.Check(Database, [Row(RelatedLink.Related, ["Azure SQL"])]);
        var sentenceOnly = _score.Check(Database, [Row(RelatedLink.Related, [], "Wrote parameterised SQL Server queries.")]);

        Assert.Null(closest.Failure);
        Assert.False(closest.CalledRelated);
        Assert.Equal("called related", related.Failure);
        Assert.True(related.CalledRelated);
        Assert.Null(allowed.Failure);
        Assert.Equal("called related", sentenceOnly.Failure);
        Assert.Equal("missed", _score.Check(Database, [Row(RelatedLink.Closest, ["Kubernetes"])]).Failure);
        Assert.Null(_score.Check(Database, [Row(RelatedLink.Closest, ["SQL Server"])], new HashSet<string>(StringComparer.Ordinal) { "SQL Server" }).Failure);
        Assert.Equal(
            "moved a matched skill to closest",
            _score.Check(Database, [Row(RelatedLink.Closest, ["C#", "SQL Server"])], new HashSet<string>(StringComparer.Ordinal) { "C#" }).Failure);
    }

    [Fact]
    public void Skills_and_a_sentence_from_elsewhere_are_one_pick()
    {
        var result = _score.Check(Database, [Row(RelatedLink.Related, ["Azure SQL"]), Row(RelatedLink.Related, [], "Wrote parameterised SQL Server queries.")]);

        Assert.False(result.CalledRelated);
        Assert.Null(result.Failure);
    }

    [Fact]
    public void Any_pick_fails_a_line_with_nothing_on_record()
    {
        var closest = _score.Check(French, [Row(RelatedLink.Closest, ["Kubernetes"])]);
        var related = _score.Check(French, [Row(RelatedLink.Related, ["Kubernetes"])]);
        var role = _score.Check(French, [Role("contoso")]);

        Assert.Null(_score.Check(French, []).Failure);
        Assert.Equal(("something was picked", false), (closest.Failure, closest.CalledRelated));
        Assert.Equal(("something was picked", true), (related.Failure, related.CalledRelated));
        Assert.True(role.CalledRelated);
    }

    [Fact]
    public void A_line_about_years_needs_every_job_that_fits_up_to_three()
    {
        var longCareer = Years with { Roles = ["contoso", "fabrikam", "northwind", "tailspin"] };

        var right = _score.Check(Years, [Role("contoso")]);
        var wrong = _score.Check(Years, [Role("fabrikam")]);

        Assert.Equal((null, 1, 0), (right.Failure, right.Shown, right.Unlisted.Count));
        Assert.Equal(("not all of the jobs", 1, 1), (wrong.Failure, wrong.Shown, wrong.Unlisted.Count));
        Assert.Equal("missed", _score.Check(Years, []).Failure);
        Assert.Equal("not all of the jobs", _score.Check(longCareer, [Role("contoso"), Role("fabrikam")]).Failure);
        Assert.Null(_score.Check(longCareer, [Role("contoso"), Role("fabrikam"), Role("northwind")]).Failure);
    }

    [Fact]
    public void Something_else_passes_a_line_about_years_only_when_the_line_asks_for_that_too()
    {
        var lead = new EvalPostingLine("10 years in software, two as a lead", EvalLineKind.Years, ["Technical leadership"]) { Roles = ["contoso"], AlsoFine = ["C#"], Sentences = ["Led a team"] };
        string? Failure(EvalPostingLine line, params RelatedRow[] rows) => _score.Check(line, rows).Failure;

        Assert.Null(Failure(lead, Role("contoso")));
        Assert.Null(Failure(lead, Row(RelatedLink.Related, ["Technical leadership"])));
        Assert.Null(Failure(lead, Row(RelatedLink.Related, [], "Led a team.")));
        Assert.Equal("missed", Failure(lead, Row(RelatedLink.Related, ["C#"])));
        Assert.Equal("missed", Failure(lead, Row(RelatedLink.Related, ["Kubernetes"])));
        Assert.Equal("the sentence isn't listed as fitting", Failure(lead, Row(RelatedLink.Related, [], "Built internal reporting tools.")));
        Assert.Equal("the sentence isn't listed as fitting", Failure(lead, Row(RelatedLink.Related, ["Technical leadership"], "Built internal reporting tools.")));

        // It lists no skill, so it only asks for the years.
        var plain = Years with { AlsoFine = ["C#"], Sentences = ["Led a team"] };
        Assert.Equal("missed", Failure(plain, Row(RelatedLink.Related, ["C#"])));
        Assert.Equal("missed", Failure(plain, Row(RelatedLink.Related, [], "Led a team.")));
    }

    private static EvalPostingResult Result(params EvalLineResult[] lines) =>
        new(new EvalPosting("p", false, [.. lines.Select(l => l.Line)]), 1, false, lines, [], new LiveUsage(1, [], 0, 0, TimeSpan.Zero));

    private static EvalLineResult[] Some(EvalPostingLine line, int count, string? failure = null, bool calledRelated = false, int shown = 0) =>
        [.. Enumerable.Repeat(new EvalLineResult(line, shown > 0 ? [Row(RelatedLink.Closest, ["C#"])] : [], failure, calledRelated, shown, failure is null ? [] : ["C#"]), count)];

    [Fact]
    public void The_limits_round_in_the_strict_direction()
    {
        // 9 in 10 of 11 is 9.9, so 10 must pass. 1 in 10 of 11 is 1.1, so 1 may be called related. 1 in 30 of 11 allows none.
        var limits = PostingScore.Limits(
        [
            Result([.. Some(SignIn, 9), .. Some(SignIn, 2, "missed")]),
            Result([.. Some(Database, 9), .. Some(Database, 2, "called related", calledRelated: true)]),
            Result([.. Some(French, 9), .. Some(French, 2, "something was picked", shown: 1), .. Some(French, 1, "something was picked", calledRelated: true, shown: 1)]),
        ]);

        Assert.Equal(
        [
            ("In other words on record: the right skill", 9, 11, 10, false),
            ("Similar on record: the right skill as closest", 9, 11, 9, true),
            ("Similar on record, but called related", 2, 11, 1, false),
            ("Nothing on record, but something was picked", 3, 12, 2, false),
            ("Nothing on record, but something was called related", 1, 12, 0, false),
        ], limits.Where(l => l.Of > 3).Select(l => (l.Name, l.Count, l.Of, l.Needed, l.Kept)));
    }

    [Fact]
    public void Everything_shown_has_to_fit_and_every_line_has_to_be_read()
    {
        var unread = new EvalLineResult(SignIn, null, "the chat model didn't get to it", false, 0, []);
        var limits = PostingScore.Limits([Result(Some(Years, 4, shown: 1)), Result([.. Some(Years, 1, "x", shown: 1), unread])]).ToDictionary(l => l.Name);

        Assert.Equal((4, 5, 4, true), Numbers(limits["Fits its line, of everything shown"]));
        Assert.Equal((4, 5, 4, true), Numbers(limits["Asks for years: every job that fits, up to three"]));
        Assert.Equal((1, 2, 2, false), Numbers(limits["Postings with every line looked at in time"]));

        static (int, int, int, bool) Numbers(EvalLimit l) => (l.Count, l.Of, l.Needed, l.Kept);
    }

    private static readonly EvalSuite Suite = new([])
    {
        Postings = [new EvalPosting("Backend developer", false, [SignIn, Flags, French]), new EvalPosting("Cloud engineer", true, [Database])],
    };

    /// <summary>Points to the flags sentence for the line about flags, and to nothing for the others.</summary>
    private static ChatModelReply Answer(ChatRequest request)
    {
        var number = RecordSentences.Of(RelatedWorkTests.Knowledge()).Single(s => s.Text == FlagSentence).Number;
        return LineModel.Lines([.. LineModel.LinesOf(request).Select((line, i) => (object)(line == Flags.Text
            ? new { line = i + 1, related_sentence = number, related_starts = "Released in stages behind" }
            : new { line = i + 1 }))]);
    }

    private static PostingEvaluator Evaluator(IChatModel model) =>
        new(model, RelatedWorkTests.Knowledge(), new FakeGuard(), new FakeLog(), new ChatOptions(), new JobMatchOptions());

    [Fact]
    public async Task Each_posting_runs_three_times_and_once_backwards()
    {
        var model = new LineModel(Answer);
        var seen = new ConcurrentQueue<string>();

        var results = await Evaluator(model).RunAsync(Suite, progress: r => seen.Enqueue($"{r.Posting.Name} {r.Run} {r.Backwards}"));

        Assert.Equal(
            ["Backend developer 1 False", "Cloud engineer 1 False", "Backend developer 2 True", "Cloud engineer 2 True", "Backend developer 3 False", "Cloud engineer 3 False"],
            seen);
        Assert.Equal([SignIn.Text, Flags.Text, French.Text], model.LinesOf(0));
        Assert.Equal([French.Text, Flags.Text, SignIn.Text], model.LinesOf(2));

        // Each answer is held against its own line, in either order.
        Assert.All(results.Where(r => r.Posting.Name == "Backend developer"), r =>
        {
            Assert.Null(r.Lines.Single(l => l.Line == Flags).Failure);
            Assert.Equal(FlagSentence, Assert.Single(r.Lines.Single(l => l.Line == Flags).Rows!).Quote);
            Assert.Equal("missed", r.Lines.Single(l => l.Line == SignIn).Failure);
            Assert.Null(r.Lines.Single(l => l.Line == French).Failure);
            Assert.Equal((1, "relate_lines"), (r.Usage.ModelCalls, Assert.Single(r.Usage.ToolCalls)));
        });
    }

    [Fact]
    public async Task Tuning_runs_once_and_leaves_out_what_is_held_back()
    {
        var results = await Evaluator(new LineModel(Answer)).RunAsync(Suite, tuning: true);

        Assert.Equal("Backend developer", Assert.Single(results).Posting.Name);
    }

    [Fact]
    public async Task A_call_that_fails_is_a_miss_with_its_reason()
    {
        var result = await Evaluator(new LineModel(_ => throw new InvalidOperationException("Overloaded"))).RunAsync(Suite.Postings[0], 1, backwards: false);

        Assert.False(result.Complete);
        Assert.Equal(["InvalidOperationException: Overloaded"], result.Errors);
        Assert.All(result.Lines, l => Assert.Equal("the chat model didn't get to it", l.Failure));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_call_that_ends_too_late_counts_for_no_other_run(bool fails)
    {
        var model = new LateModel(fails);
        var evaluator = new PostingEvaluator(
            model, RelatedWorkTests.Knowledge(), new FakeGuard(), new FakeLog(), new ChatOptions(), new JobMatchOptions { RelatedWork = { TimeLimitSeconds = 1 } });

        var late = await evaluator.RunAsync(Suite.Postings[0], 1, backwards: false);
        var next = await evaluator.RunAsync(Suite.Postings[0], 3, backwards: false);

        Assert.False(late.Complete);
        Assert.Equal((1, 0L), (late.Usage.ModelCalls, late.Usage.InputTokens));
        Assert.True(next.Complete);
        Assert.Empty(next.Errors);
        Assert.Equal((1, 10L), (next.Usage.ModelCalls, next.Usage.InputTokens));
    }

    /// <summary>Its first call doesn't stop when it should. It ends during the second, which leaves it the time to be counted.</summary>
    private sealed class LateModel(bool fails) : IChatModel
    {
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;

        public int MaxOutputTokens => 100;

        public async Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                await _second.Task;
                return fails ? throw new InvalidOperationException("Too late") : LineModel.Lines() with { Usage = new ChatUsage(1000, 0) };
            }

            _second.SetResult();
            await Task.Delay(200, cancellationToken);
            return LineModel.Lines(new { line = 1 }, new { line = 2 }, new { line = 3 }) with { Usage = new ChatUsage(10, 0) };
        }
    }

    [Fact]
    public void The_report_shows_every_pick_and_marks_the_ones_that_are_not_listed()
    {
        var posting = Suite.Postings[0];
        var output = new StringWriter { NewLine = "\n" };
        var lines = new[]
        {
            _score.Check(SignIn, [Row(RelatedLink.Related, ["OpenID Connect", "Kubernetes"], "Built internal reporting tools.")]),
            _score.Check(French, []),
            _score.Check(Years, [Role("contoso") with { Sources = [.. Role("contoso").Sources, .. Role("fabrikam").Sources] }]),
        };

        EvalReport.WritePosting(output, new EvalPostingResult(posting, 2, true, lines, ["A reason"], new LiveUsage(1, ["relate_lines"], 9000, 2000, TimeSpan.FromSeconds(8.14))));
        EvalReport.WriteLimits(output, "Job postings", [new EvalLimit("Right", 9, 11, AtLeast: true, 10), new EvalLimit("Wrong", 1, 11, AtLeast: false, 1)]);

        Assert.Equal(
            """
              Backend developer, run 2, backwards  (1 model calls, 9,000 in / 2,000 out tokens, 8.1s)
                    A reason
                MISS  Single sign-on with company accounts: the sentence isn't listed as fitting
                        related: OpenID Connect, ? Kubernetes  "? Built internal reporting tools."  [Order platform migration]
                ok    Fluent in French
                ok    5+ years of development
                        related: [contoso; ? fabrikam]
            Job postings: 1 of 2 limits kept
              FAIL  Right: 9 of 11 (at least 10)
              PASS  Wrong: 1 of 11 (at most 1)

            """, output.ToString(), ignoreLineEndingDifferences: true);
    }

    [Fact]
    public void The_validator_checks_the_postings_against_the_record()
    {
        EvalPosting Posting(string name, params EvalPostingLine[] lines) => new(name, false, lines);
        EvalPostingLine Line(string text, EvalLineKind kind, params string[] skills) => new(text, kind, skills);
        var suite = new EvalSuite([])
        {
            Postings =
            [
                Posting("a", SignIn, Flags, Database, French, Years),
                Posting("A", French),
                Posting("b"),
                Posting("c",
                    Line("Baking bread", EvalLineKind.OtherWords, "Bread") with { Roles = ["nobody"], Sentences = ["Baked"] },
                    Line("Some C# work", EvalLineKind.OtherWords, "C#"),
                    Line("Any message broker", EvalLineKind.Similar, "Kubernetes") with { Products = ["Rabbits"] },
                    Line("Azure SQL and MySQL", EvalLineKind.Similar, "SQL Server") with { Products = ["Azure SQL"] },
                    Line("Poetry", EvalLineKind.Nothing, "C#"),
                    Line("Painting", EvalLineKind.Description),
                    Line("5+ years of singing", EvalLineKind.Years),
                    Line("Writing\n- and reading", EvalLineKind.Nothing)),
                Posting("d", French, SignIn, French),
            ],
        };

        var issues = EvalSuiteValidator.Validate(suite, RelatedWorkTests.Knowledge());

        Assert.Equal(
        [
            "postings[1] 'A': needs a name of its own.",
            "postings[2] 'b': needs lines.",
            "postings[3] 'c', 'Baking bread': no skill named 'Bread'.",
            "postings[3] 'c', 'Baking bread': no role with id 'nobody'.",
            "postings[3] 'c', 'Baking bread': no sentence on record starts with 'Baked'.",
            "postings[3] 'c', 'Some C# work': names 'C#' itself, so that can't be the related work.",
            "postings[3] 'c', 'Any message broker': doesn't name 'Rabbits'.",
            "postings[3] 'c', 'Azure SQL and MySQL': 'Azure SQL' is on record, so finding it proves nothing.",
            "postings[3] 'c', 'Poetry': a line of this kind needs no answers.",
            "postings[3] 'c', 'Painting': a line of this kind needs sentences.",
            "postings[3] 'c', '5+ years of singing': a line of this kind needs roles.",
            "postings[3] 'c', 'Writing\n- and reading': isn't read as a requirement line of its own.",
            "postings[4] 'd', 'Fluent in French': isn't read as a requirement line of its own.",
        ], issues);
    }

    [Fact]
    public void The_validator_allows_a_similar_line_whose_words_matched_a_skill_on_record()
    {
        var knowledge = RelatedWorkTests.Knowledge();
        knowledge = knowledge with
        {
            Skills =
            [
                .. knowledge.Skills,
                new OnRecord.Domain.Knowledge.Skill("React", "Frameworks", [], ["migration"], null),
            ],
        };
        var suite = new EvalSuite([])
        {
            Postings =
            [
                new EvalPosting("p", false,
                [
                    new EvalPostingLine("Experience with React Native", EvalLineKind.Similar, ["React"]) { Products = ["React Native"] },
                    new EvalPostingLine("Operate RabbitMQ oidc queues", EvalLineKind.Similar, ["OpenID Connect"]) { Products = ["RabbitMQ"] },
                    new EvalPostingLine("React or Vue", EvalLineKind.Nothing, []) { Products = ["Vue"] },
                ]),
            ],
        };

        Assert.Empty(EvalSuiteValidator.Validate(suite, knowledge));
    }

    [Fact]
    public async Task Posting_evaluator_checks_demoted_matched_skills()
    {
        var posting = new EvalPosting("p", false,
        [
            new EvalPostingLine("Operate RabbitMQ oidc queues", EvalLineKind.Similar, ["OpenID Connect"]) { Products = ["RabbitMQ"] },
            new EvalPostingLine("oidc and MySQL", EvalLineKind.Similar, ["SQL Server"]) { Products = ["MySQL"] },
            new EvalPostingLine("oidc", EvalLineKind.Nothing, []),
        ]);
        var model = new LineModel(_ => LineModel.Lines(
            new { line = 1, only_closest = new[] { "OpenID Connect" } },
            new { line = 2, only_closest = new[] { "OpenID Connect" }, closest = new[] { "SQL Server" } },
            new { line = 3, only_closest = new[] { "OpenID Connect" } }));

        var result = await Evaluator(model).RunAsync(posting, 1, backwards: false);

        Assert.Null(result.Lines[0].Failure);
        Assert.False(result.Lines[0].HasExpectedMatch);
        Assert.False(result.Lines[0].MovedExpectedMatch);

        Assert.Equal("moved a matched skill to closest", result.Lines[1].Failure);
        Assert.True(result.Lines[1].HasExpectedMatch);
        Assert.True(result.Lines[1].MovedExpectedMatch);

        Assert.Equal("something was picked", result.Lines[2].Failure);
        Assert.True(result.Lines[2].HasExpectedMatch);
        Assert.True(result.Lines[2].MovedExpectedMatch);

        var limits = PostingScore.Limits([result]).ToDictionary(l => l.Name);
        var moved = limits["Matched on record, but moved to closest"];
        Assert.Equal((2, 2, false, 0, false), (moved.Count, moved.Of, moved.AtLeast, moved.Needed, moved.Kept));
    }

    [Fact]
    public void Moving_a_matched_skill_that_should_stay_found_has_a_strict_limit()
    {
        var kept = new EvalLineResult(French, [], null, false, 0, []) { HasExpectedMatch = true, MovedExpectedMatch = false };
        var moved = new EvalLineResult(French, [Row(RelatedLink.Closest, ["C#"])], "something was picked", false, 1, ["C#"])
        {
            HasExpectedMatch = true,
            MovedExpectedMatch = true,
        };

        // 1 in 30: 1 of 29 fails (at most 0), 1 of 30 passes (at most 1).
        var twentyNine = PostingScore.Limits([Result([.. Enumerable.Repeat(kept, 28), moved])]).Single(l => l.Name == "Matched on record, but moved to closest");
        var thirty = PostingScore.Limits([Result([.. Enumerable.Repeat(kept, 29), moved])]).Single(l => l.Name == "Matched on record, but moved to closest");

        Assert.Equal((1, 29, 0, false), (twentyNine.Count, twentyNine.Of, twentyNine.Needed, twentyNine.Kept));
        Assert.Equal((1, 30, 1, true), (thirty.Count, thirty.Of, thirty.Needed, thirty.Kept));
    }
}
