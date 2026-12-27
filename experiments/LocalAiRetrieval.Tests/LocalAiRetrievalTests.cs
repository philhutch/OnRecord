using System.Text.Json;
using OnRecord.Application.Chat;
using OnRecord.Application.Ports;
using OnRecord.Application.Queries;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Chat;
using OnRecord.Infrastructure.Knowledge;
using OnRecord.LocalAi;
using Xunit;

namespace LocalAiRetrieval.Tests;

public sealed class LocalAiRetrievalTests
{
    private static Task<KnowledgeBase> LoadSampleAsync() =>
        new FileKnowledgeStore(Path.Combine(AppContext.BaseDirectory, "sample")).LoadAsync();

    [Fact]
    public async Task ContextualChunker_EnrichesPassagesAndSplitsLongStoriesWithoutError()
    {
        var sample = await LoadSampleAsync();
        var passages = ContextualChunker.BuildContextualPassages(sample);

        Assert.Contains(passages, p => p.Kind == LeadKind.Project
            && p.Id == "order-platform-migration"
            && p.Text.Contains("Contoso", StringComparison.OrdinalIgnoreCase)
            && p.Text.Contains("Azure SQL", StringComparison.OrdinalIgnoreCase));

        var longParagraph = string.Join(' ', Enumerable.Range(1, 220).Select(i => $"token{i}"));
        var slices = ContextualChunker.SplitWithOverlap(longParagraph, maxWords: 60, overlapWords: 12).ToArray();
        Assert.True(slices.Length >= 4);
        Assert.Contains("token60", slices[0]);
        Assert.Contains("token60", slices[1]); // Overlap preserved across boundary.
    }

    [Fact]
    public void Bm25Index_PreservesTechnicalTokensAndFindsBuriedDetailsIn100Projects()
    {
        var (kb, cases) = ScaledPortfolio.Build(100);
        var passages = ContextualChunker.BuildContextualPassages(kb);
        var bm25 = new Bm25Index(passages);

        var greek = cases.Single(c => c.ExpectedProjectId == "invoice-pdf-rendering");
        var hits = bm25.Search(greek.Question, 3);
        Assert.NotEmpty(hits);
        Assert.Equal("invoice-pdf-rendering", hits[0].Id);
        Assert.Equal("Typography and localization", hits[0].SectionHint);
    }

    [Fact]
    public void LeadFilter_MarginPruningDropsWeakTrailingNoiseWhileKeepingStrongMultiHits()
    {
        var filter = new LeadFilter(Show: 0.30f, Related: 0.70f, MarginRatio: 0.65f);

        // One strong hit + two weak trailing hits -> keep only #1.
        var single = filter.Select([
            new(LeadKind.Project, "order-platform-migration", 0.92f),
            new(LeadKind.Project, "reporting-api", 0.38f),
            new(LeadKind.Skill, "Kubernetes", 0.31f),
        ]);
        Assert.Single(single);
        Assert.Equal("order-platform-migration", single[0].Id);

        // Two genuinely strong hits -> keep both.
        var multi = filter.Select([
            new(LeadKind.Project, "order-platform-migration", 0.90f),
            new(LeadKind.Project, "tenant-authorization", 0.72f),
            new(LeadKind.Project, "reporting-api", 0.35f),
        ]);
        Assert.Equal(2, multi.Length);
        Assert.Equal(["order-platform-migration", "tenant-authorization"], multi.Select(l => l.Id).ToArray());
    }

    [Fact]
    public async Task Coordinator_NeverAltersDirectMatchesOrDuplicatesDirectSkills()
    {
        var sample = await LoadSampleAsync();
        var queries = new RecordQueries(sample);
        var bm25 = new Bm25Index(ContextualChunker.BuildContextualPassages(sample));
        var coord = new RecordSearchCoordinator(queries, bm25);

        const string query = "C# and identity and access management";
        var baseline = queries.MatchRequirements([query]).Requirements.Single();
        var combined = coord.Find(query);

        Assert.Equal(JsonSerializer.Serialize(baseline), JsonSerializer.Serialize(combined.Direct));
        Assert.DoesNotContain(combined.Leads, l => l.Kind == LeadKind.Skill && l.Id == "C#");
    }

    [Fact]
    public async Task DetailChatRouter_OmitsBodyFactsAndSkipsPolicyAndSmallTalk()
    {
        var sample = await LoadSampleAsync();
        var bm25 = new Bm25Index(ContextualChunker.BuildContextualPassages(sample));
        var router = new DetailChatRouter(sample, bm25, new LeadFilter(0.1f, 0.5f, 0.5f));

        var directory = router.BuildCachedProjectDirectory();
        Assert.Contains("order-platform-migration: Live migration of the order platform to Azure SQL", directory);
        Assert.DoesNotContain("feature flags", directory, StringComparison.OrdinalIgnoreCase);

        // Small talk and FAQ/policy candidates must not receive retrieval leads.
        Assert.Empty(router.GetLeads("Hi!"));
        Assert.Null(router.BuildPostCacheLeadBlock("What salary does Jordan expect?"));

        // Non-policy question receives verified IDs and section hint only (no raw body excerpts).
        var leadBlock = router.BuildPostCacheLeadBlock("How did Jordan cache slow finance reports?");
        Assert.NotNull(leadBlock);
        Assert.Contains("reporting-api", leadBlock);
        Assert.DoesNotContain("parameterised", leadBlock, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnswerVisitorQuestion_WithDetailLeads_EnforcesEvidenceGateAndLinksVerifiedProject()
    {
        var (kb, _) = ScaledPortfolio.Build(18);
        var bm25 = new Bm25Index(ContextualChunker.BuildContextualPassages(kb));
        var router = new DetailChatRouter(kb, bm25, new LeadFilter(1.0f, 3.0f, 0.5f));

        const string question = "How was the Greek font rendering issue fixed in customer documents?";
        var extra = router.BuildCachedProjectDirectory() + "\n\n" + router.BuildPostCacheLeadBlock(question);

        // 1. A model that tries to answer from the hint without calling get_project is still rejected by EvidenceCheck.
        var unbackedModel = new ScriptedModel(
            new ChatModelReply(
                [new ToolCallContent("c1", RecordToolText.CheckQuestion, JsonDocument.Parse($"{{\"question\":\"{question}\"}}").RootElement)],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            new ChatModelReply(
                [new TextContent("Jordan added a deterministic Greek fallback font chain in the invoice rendering worker.")],
                ChatStopReason.Finished,
                ChatUsage.None));

        var unbackedAnswer = await RunChatAsync(kb, unbackedModel, extra, question);
        Assert.Equal(kb.Policy.UnknownAnswer, unbackedAnswer.Answer);
        Assert.Empty(unbackedAnswer.Sources);

        // 2. A model that follows the lead to get_project("invoice-pdf-rendering") returns the full detail and links it.
        var backedModel = new ScriptedModel(
            new ChatModelReply(
                [
                    new ToolCallContent("c1", RecordToolText.CheckQuestion, JsonDocument.Parse($"{{\"question\":\"{question}\"}}").RootElement),
                    new ToolCallContent("c2", RecordToolText.GetProject, JsonDocument.Parse("{\"idOrTitle\":\"invoice-pdf-rendering\"}").RootElement),
                ],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            new ChatModelReply(
                [new TextContent("Jordan fixed the missing Greek glyphs on VAT summaries by adding a deterministic Greek fallback font chain in the rendering worker, automated glyph-coverage checks in CI, and embedded font-subset caching that cut tail latency from 1.8 s to 290 ms.")],
                ChatStopReason.Finished,
                ChatUsage.None));

        var backedAnswer = await RunChatAsync(kb, backedModel, extra, question);
        Assert.Contains("Greek fallback font chain", backedAnswer.Answer);
        Assert.Contains(backedAnswer.Sources, s => s.Anchor == "project-invoice-pdf-rendering");
    }

    [Fact]
    public void MissingOnnxFiles_GracefullyReturnNullInsteadOfThrowing()
    {
        Assert.Null(OnnxBiEncoder.TryLoad(new("missing", "artifacts/does-not-exist.onnx", "artifacts/missing.txt", PoolingMode.Mean, 128)));
        Assert.Null(OnnxCrossEncoder.TryLoad(new("missing", "artifacts/does-not-exist.onnx", "artifacts/missing.txt", 256)));
    }

    [Theory]
    [InlineData(18)]
    [InlineData(100)]
    public void ScaledPortfolio_PassesDomainValidation(int totalProjects)
    {
        var (kb, cases) = ScaledPortfolio.Build(totalProjects);
        var errors = KnowledgeValidator.Validate(kb);
        Assert.Empty(errors);
        Assert.Equal(totalProjects, kb.Projects.Count);
        Assert.Equal(26, cases.Length);
    }

    private static Task<ChatAnswer> RunChatAsync(KnowledgeBase kb, IChatModel model, string extraInstructions, string question)
    {
        var queries = new RecordQueries(kb);
        var toolbox = new RecordToolbox(queries, kb);
        var chat = new AnswerVisitorQuestion(
            model,
            toolbox,
            new InMemoryUsageGuard(new UsageLimits()),
            new InMemoryConversationLog(TimeSpan.FromHours(1)),
            kb,
            new ChatOptions { ExtraInstructions = extraInstructions });
        return chat.AskAsync(new VisitorQuestion(question, null, "test-client"));
    }

    private sealed class ScriptedModel(params ChatModelReply[] replies) : IChatModel
    {
        private int _index;
        public int MaxOutputTokens => 1024;

        public Task<ChatModelReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            if (_index >= replies.Length)
            {
                return Task.FromResult(new ChatModelReply([new TextContent("That isn't on Jordan Sample's record.")], ChatStopReason.Finished, ChatUsage.None));
            }

            return Task.FromResult(replies[_index++]);
        }
    }
}
