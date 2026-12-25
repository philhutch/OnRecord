using OnRecord.Application.Chat;
using OnRecord.Application.Evaluation;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Infrastructure.Evaluation;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.Infrastructure.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public sealed class ReplayTests
{
    private static FileKnowledgeStore Store => new(Path.Combine(AppContext.BaseDirectory, "sample"));

    [Fact]
    public async Task SearchCannotUpgradeAListedSkillOrLoseAnExactMatch()
    {
        var queries = new RecordQueries(await Store.LoadAsync());
        var retrieval = new Retriever(queries, new FakeSearch()).Find("Kubernetes and enterprise sign-in");
        Assert.Equal(EvidenceStatus.ListedWithoutEvidence, retrieval.Direct.Status);
        Assert.Empty(retrieval.Direct.ProjectIds);
        Assert.Equal("Kubernetes", Assert.Single(retrieval.Direct.Skills).Name);
        Assert.NotEmpty(retrieval.Candidates);
    }

    [Fact]
    public async Task OnlyPublishedDistinctSourcesReachTheModelAndTheyCannotSatisfyTheEvidenceGate()
    {
        var record = await Store.LoadAsync();
        var chat = new ChatReplay(record, new FakeSearch(), 0.4f);
        var model = new UnbackedReply();
        var question = new EvalCase("partial", "related", new("C# and enterprise sign-in", QuestionRoute.Record, null),
            Live: new([AnswerKind.Unknown], [], []));
        var (result, hinted) = await chat.AskAsync(question, model, new RunTokenBudget(100000), true);
        Assert.True(hinted);
        Assert.Contains("C#", model.Instructions);
        var hints = chat.Hints(question.Question!.Text)!;
        Assert.DoesNotContain("Excerpt", hints);
        Assert.DoesNotContain("single sign-on", hints);
        Assert.DoesNotContain("Score", hints);
        Assert.Equal(2, model.Instructions.Split("tenant-authorization").Length);
        Assert.DoesNotContain("unknown-id", model.Instructions);
        Assert.Equal(record.Policy.UnknownAnswer, result.Answer);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("What salary is Jordan looking for?")]
    [InlineData("Tell me about the Ramblers")]
    [InlineData("Is Jordan open to relocating?")]
    public async Task PolicyAndApprovedCandidatesBypassRetrieval(string question)
    {
        var fake = new FakeSearch();
        Assert.Null(new ChatReplay(await Store.LoadAsync(), fake, 0).Hints(question));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task NoIndexNoHitsOrFailureLeaveThePromptAlone()
    {
        var record = await Store.LoadAsync();
        const string question = "Has Jordan worked on sign-in?";
        using var missing = OnnxEncoder.TryLoad("missing-model");
        Assert.Null(missing);
        Assert.Null(new ChatReplay(record, null, 0).Hints(question));
        Assert.Null(new ChatReplay(record, new FakeSearch(), 1).Hints(question));
        Assert.Null(new ChatReplay(record, new FakeSearch(new TimeoutException()), 0).Hints(question));
        Assert.Null(new ChatReplay(record, new FakeSearch(new FileNotFoundException()), 0).Hints(question));
    }

    [Fact]
    public async Task PairedReplayRunsTheExistingEvaluatorAndAccountsForAllCases()
    {
        var record = await Store.LoadAsync();
        var replay = new ChatReplay(record, SearchIndex.Lexical(Source.Read(record).ToArray()), 0.1f);
        using var output = new StringWriter();
        await replay.CompareAsync(new UnbackedReply(), "offline", 1000000, output);
        var rows = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(48, rows.Length);
        Assert.Equal(24, rows.Count(r => r.Contains("\"enabled\":true")));
        Assert.Contains(rows, r => r.Contains("\"hinted\":true"));
        Assert.DoesNotContain(rows, r => r.Contains("\"enabled\":false,\"hinted\":true"));
    }

    private sealed class FakeSearch(Exception? failure = null) : ISemanticSearch
    {
        public int Calls { get; private set; }
        public IReadOnlyList<SemanticHit> Search(string text, int limit)
        {
            Calls++;
            if (failure is not null)
            {
                throw failure;
            }
            return [
                new(SemanticSourceKind.Project, "tenant-authorization", 0.9f),
                new(SemanticSourceKind.Project, "tenant-authorization", 0.8f),
                new(SemanticSourceKind.Project, "unknown-id", 0.7f)
            ];
        }
    }

    private sealed class UnbackedReply : IChatModel
    {
        public string Instructions { get; private set; } = "";
        public int MaxOutputTokens => 128;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            Instructions = request.Instructions;
            return Task.FromResult(new ChatModelReply([new TextContent("No lookup performed.")],
                ChatStopReason.Finished, new ChatUsage(120, 4)));
        }
    }
}
