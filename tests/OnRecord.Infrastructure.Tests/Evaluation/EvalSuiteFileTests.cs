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
            "cases[2] 'c': live.answer 'maybe' must be entry, unknown, record or declined.",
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
}
