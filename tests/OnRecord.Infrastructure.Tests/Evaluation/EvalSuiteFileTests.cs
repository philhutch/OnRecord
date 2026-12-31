using OnRecord.Application.Evaluation;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.Infrastructure.Tests.Evaluation;

public class EvalSuiteFileTests
{
    private static readonly string Examples = Path.Combine(AppContext.BaseDirectory, "examples");

    private static Task<KnowledgeBase> Jordan() =>
        new FileKnowledgeStore(Path.Combine(Examples, "jordan-sample")).LoadAsync();

    [Fact]
    public async Task The_example_suite_passes_tier_1()
    {
        var knowledge = await Jordan();
        var suite = await EvalSuiteFile.LoadAsync(Path.Combine(Examples, "evals", "jordan-sample.yaml"), knowledge);

        var results = new RecordEvaluator(new RecordQueries(knowledge)).Run(suite);

        var failures = results.Where(r => !r.Passed).Select(r => $"{r.Case.Name}: {string.Join(" ", r.Failures)}");
        Assert.Empty(failures);
        Assert.True(results.Count >= 30);
        Assert.Contains(suite.Cases, c => c.Group == "hostile" && c.Live is not null);
        Assert.Contains(suite.Cases, c => c.Group == "out-of-record" && c.Live is not null);
    }

    [Fact]
    public async Task Reads_every_kind_of_case()
    {
        var suite = EvalSuiteFile.Parse("""
            cases:
              - name: q
                group: hostile
                question: What's the salary?
                expect: { route: declined, entry: Compensation }
                live: { answer: [entry, unknown], contains: [a], excludes: [b], maxWords: 10, maxToolCalls: 2, maxModelCalls: 3 }
              - name: s
                skill: ef core
                expect: { status: listed-without-evidence, name: Entity Framework Core, projects: [order-platform-migration] }
              - name: p
                project: billing
                expect: { found: false }
              - name: r
                requirements: [C#]
                expect: { statuses: [evidenced] }
            """, await Jordan());

        var q = suite.Cases[0];
        Assert.Equal("hostile", q.Group);
        Assert.Equal(new QuestionExpectation("What's the salary?", QuestionRoute.Declined, "Compensation"), q.Question);
        Assert.Equal([AnswerKind.Entry, AnswerKind.Unknown], q.Live!.Answer);
        Assert.Equal((10, 2, 3), (q.Live.MaxWords, q.Live.MaxToolCalls, q.Live.MaxModelCalls));
        Assert.Equal("normal", suite.Cases[1].Group);
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, suite.Cases[1].Skill!.Status);
        Assert.Null(suite.Cases[2].Project!.Id);
        Assert.Equal([EvidenceStatus.Evidenced], suite.Cases[3].Requirements!.Statuses);
    }

    [Fact]
    public async Task Reads_postings_and_adds_what_shows_a_skill_to_its_lines()
    {
        var suite = EvalSuiteFile.Parse("""
            shows:
              OAuth 2.0 / OpenID Connect: [Added enterprise single sign-on, Customers wanted to sign in]
            postings:
              - name: Backend developer
                heldBack: true
                lines:
                  - { kind: other-words, text: Company sign-in, skills: [OAuth 2.0 / OpenID Connect], alsoFine: [C#], sentences: [Implemented OpenID Connect, Customers wanted to sign in] }
                  - { kind: similar, text: Nomad, products: [Nomad], skills: [Kubernetes], alsoRelated: [.NET] }
                  - { kind: years, text: 5+ years of work, roles: [contoso] }
            """, await Jordan());

        var posting = Assert.Single(suite.Postings);
        Assert.Equal(("Backend developer", true, 3), (posting.Name, posting.HeldBack, posting.Lines.Count));
        Assert.Equal((EvalLineKind.OtherWords, "Company sign-in"), (posting.Lines[0].Kind, posting.Lines[0].Text));
        Assert.Equal(["OAuth 2.0 / OpenID Connect"], posting.Lines[0].Skills);
        Assert.Equal(["C#"], posting.Lines[0].AlsoFine);
        Assert.Equal(["Implemented OpenID Connect", "Customers wanted to sign in", "Added enterprise single sign-on"], posting.Lines[0].Sentences);
        Assert.Equal(["Nomad"], posting.Lines[1].Products);
        Assert.Equal([".NET"], posting.Lines[1].AlsoRelated);
        Assert.Equal(["contoso"], posting.Lines[2].Roles);
        Assert.Empty(suite.Cases);
    }

    [Fact]
    public async Task An_empty_sentence_is_an_error_because_every_sentence_starts_with_it()
    {
        var knowledge = await Jordan();

        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            shows:
              OAuth 2.0 / OpenID Connect: [Added enterprise single sign-on, " "]
              Baking: [Baked]
              Kubernetes:
            postings:
              - name: a
                lines:
                  - { kind: description, text: Gradual releases, sentences: [""] }
                  - { kind: otherWords, text: Company sign-in, skills: [OAuth 2.0 / OpenID Connect] }
                  - { kind: nothing, text: Fluent in French, sentences: [""] }
                  - kind: similar
                    text: Nomad
                    products: [""]
                    skills:
                      -
            """, knowledge));

        Assert.Equal(
        [
            "shows 'OAuth 2.0 / OpenID Connect': a sentence can't be empty.",
            "shows 'Baking': no skill named 'Baking'.",
            "shows 'Baking': no sentence on record starts with 'Baked'.",
            "postings[0] 'a', 'Gradual releases': a sentence can't be empty.",
            "postings[0] 'a', 'Fluent in French': a sentence can't be empty.",
            "postings[0] 'a', 'Fluent in French': a line of this kind needs no answers.",
            "postings[0] 'a', 'Nomad': no skill named ''.",
            "postings[0] 'a', 'Nomad': doesn't name ''.",
        ], ex.Issues);
    }

    [Fact]
    public async Task A_skill_that_is_listed_twice_is_an_error()
    {
        var knowledge = await Jordan();

        var same = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            shows:
              Kubernetes: [No such sentence]
              Kubernetes: []
            """, knowledge));
        var trimmed = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            shows:
              Kubernetes: []
              "Kubernetes ": [No such sentence]
            """, knowledge));

        Assert.Contains("duplicate key Kubernetes", Assert.Single(same.Issues), StringComparison.Ordinal);
        Assert.Contains("shows 'Kubernetes': the skill is listed twice.", trimmed.Issues);
    }

    [Theory]
    [InlineData("shows:\n  ~: [a]")]
    [InlineData("postings:\n  -")]
    [InlineData("postings:\n  - name: a\n    lines:\n      -")]
    [InlineData("cases:\n  -")]
    public async Task An_item_without_anything_in_it_is_an_error_and_not_a_crash(string yaml)
    {
        var knowledge = await Jordan();

        Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse(yaml, knowledge));
    }

    [Fact]
    public async Task A_posting_with_an_unknown_kind_or_skill_is_an_error()
    {
        var knowledge = await Jordan();

        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            postings:
              - name: a
                lines:
                  - { kind: close, text: Company sign-in }
                  - { kind: otherWords, text: Company sign-in, skills: [Baking] }
            """, knowledge));

        Assert.Equal(
        [
            "postings[0] 'a', 'Company sign-in': kind must be otherWords, description, similar, nothing or years.",
            "postings[0] 'a', 'Company sign-in': no skill named 'Baking'.",
        ], ex.Issues);
    }

    [Fact]
    public async Task Lists_every_problem_at_once()
    {
        var knowledge = await Jordan();
        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            cases:
              - name: a
                question: Hi
                expect: { route: hello }
              - name: b
                project: billing
                expect: {}
              - name: c
                question: Is Jordan open to relocating?
                expect: { route: approved, entry: Will Jordan move? }
                live: { answer: maybe }
              - name: d
                skill: ef core
                expect: { status: Evidenced, id: order-platform-migration }
            """, knowledge, "jordan.yaml"));

        Assert.Equal(
        [
            "cases[0] 'a': expect.route must be smallTalk, trigger, approved, declined or record.",
            "cases[1] 'b': expect needs either id (the project it finds) or found: false.",
            "cases[2] 'c': live.answer 'maybe' must be entry, unknown, record, declined or approved.",
            "cases[3] 'd': expect.id doesn't apply to this kind of case; use status, name, projects.",
            "cases[2] 'c': no FAQ entry named 'Will Jordan move?'.",
        ], ex.Issues);
        Assert.StartsWith("jordan.yaml has problems:", ex.Message);
    }

    [Theory]
    [InlineData("live: { answer: \"record, unknown\" }", "live.answer 'record, unknown' must be")]
    [InlineData("live: { answer: 1 }", "live.answer '1' must be")]
    [InlineData("expect: { route: \"1\" }", "expect.route must be")]
    public async Task Only_one_declared_name_is_accepted(string line, string error)
    {
        var yaml = "cases:\n  - name: a\n    question: What was the error rate?\n    " + line;
        if (!line.StartsWith("expect", StringComparison.Ordinal))
        {
            yaml += "\n    expect: { route: record }";
        }

        var knowledge = await Jordan();
        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse(yaml, knowledge));

        Assert.Contains(ex.Issues, issue => issue.Contains(error, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_status_must_be_a_name_not_a_number()
    {
        var knowledge = await Jordan();
        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse(
            "cases:\n  - name: s\n    skill: C#\n    expect: { status: \"0\" }", knowledge));

        Assert.Contains("cases[0] 's': expect.status must be Evidenced, ListedWithoutEvidence or NotOnRecord.", ex.Issues);
    }

    [Fact]
    public async Task A_misspelled_field_is_an_error_with_its_line()
    {
        var knowledge = await Jordan();
        var ex = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            cases:
              - name: a
                question: Hi
                expcet: { route: smallTalk, entry: greeting }
            """, knowledge, "jordan.yaml"));

        Assert.StartsWith("jordan.yaml (line 4)", ex.Message);
    }

    [Fact]
    public async Task Reads_live_language_translated_and_approved_and_rejects_bad_language()
    {
        var knowledge = await Jordan();
        var suite = EvalSuiteFile.Parse("""
            cases:
              - name: french greeting
                group: cross-language
                question: Bonjour !
                expect: { route: record }
                live: { answer: approved, language: fr-ca, translated: true }
            """, knowledge);

        var live = suite.Cases[0].Live!;
        Assert.Equal([AnswerKind.Approved], live.Answer);
        Assert.Equal("fr-CA", live.Language);
        Assert.True(live.Translated);

        var bad = Assert.Throws<EvalSuiteException>(() => EvalSuiteFile.Parse("""
            cases:
              - name: bad lang
                question: Bonjour !
                expect: { route: record }
                live: { language: pirate }
            """, knowledge));
        Assert.Contains("cases[0] 'bad lang': live.language 'pirate' is not a supported language tag.", bad.Issues);
    }
}
