using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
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
    public void PassageBuilder_RespectsTokenBudgetEvenWithLongSkillList()
    {
        var (kb, _) = ScaledPortfolio.Build(18);
        var manySkills = Enumerable.Range(1, 14).Select(i => $"Distributed.Framework.{i:D2}").ToList();
        var longStory = string.Join(' ', Enumerable.Range(1, 90).Select(i => $"component{i}/sub-module-{i}"));
        var heavyProject = new Project(
            "heavy-skill-project",
            "Enterprise integration platform",
            kb.Roles[0].Id,
            new MonthYear(2024, 1),
            new MonthYear(2024, 6),
            manySkills,
            "Coordinates enterprise event workflows across fourteen frameworks.",
            longStory);

        var extended = kb with { Projects = [.. kb.Projects, heavyProject] };

        // Simulate subword expansion (>1 token per word, like WordPiece on dotted/hyphenated technical terms).
        static int SubwordCounter(string text) =>
            text.Split([' ', '.', '-', '/', ',', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Length + 2;

        var plain = PassageBuilder.BuildPlainPassages(extended, SubwordCounter, maxTokens: 120, overlapTokens: 15);
        var contextual = PassageBuilder.BuildContextualPassages(extended, SubwordCounter, maxTokens: 120, overlapTokens: 15);

        var heavyPlain = plain.Where(p => p.Id == "heavy-skill-project").ToArray();
        var heavyCtx = contextual.Where(p => p.Id == "heavy-skill-project").ToArray();

        Assert.True(heavyPlain.Length >= 3);
        Assert.True(heavyCtx.Length >= 3);
        Assert.All(heavyPlain, p => Assert.True(SubwordCounter(p.Text) <= 120));
        Assert.All(heavyCtx, p => Assert.True(SubwordCounter(p.Text) <= 120));
        // Tail token must survive in the final slice instead of being truncated.
        Assert.Contains(heavyPlain, p => p.Text.Contains("component90/sub-module-90"));
        Assert.Contains(heavyCtx, p => p.Text.Contains("component90/sub-module-90"));
    }

    [Theory]
    [InlineData("database", "databases")]
    [InlineData("service", "services")]
    [InlineData("message", "messages")]
    [InlineData("release", "releases")]
    [InlineData("pipeline", "pipelines")]
    [InlineData("queue", "queues")]
    [InlineData("process", "processes")]
    [InlineData("box", "boxes")]
    [InlineData("match", "matches")]
    public void Bm25Index_MatchesCommonPluralPairs(string singular, string plural)
    {
        var passages = new RecordPassage[]
        {
            new(LeadKind.Project, "p1", $"Split one {singular} per customer"),
            new(LeadKind.Project, "p2", "Unrelated marketing brochure layout"),
        };
        var bm25 = new Bm25Index(passages);

        var hitsFromPlural = bm25.Search(plural, 2);
        Assert.NotEmpty(hitsFromPlural);
        Assert.Equal("p1", hitsFromPlural[0].Id);

        var reversePassages = new RecordPassage[]
        {
            new(LeadKind.Project, "p1", $"Managed multiple {plural} across regions"),
            new(LeadKind.Project, "p2", "Unrelated marketing brochure layout"),
        };
        var hitsFromSingular = new Bm25Index(reversePassages).Search(singular, 2);
        Assert.NotEmpty(hitsFromSingular);
        Assert.Equal("p1", hitsFromSingular[0].Id);
    }

    [Fact]
    public void Bm25Index_MatchesHyphenatedAndSplitFormsAndHandlesOwnerNameDynamically()
    {
        var passages = new RecordPassage[]
        {
            new(LeadKind.Project, "p1", "Rolled out changes behind a feature-flag toggle with sample payloads"),
            new(LeadKind.Project, "p2", "Maintained office printer supplies"),
        };

        // Owner name is "Alex Rivera" — "sample" must remain searchable as an ordinary word!
        var bm25 = new Bm25Index(passages, profileName: "Alex Rivera");

        var flagHits = bm25.Search("feature flags", 2);
        Assert.NotEmpty(flagHits);
        Assert.Equal("p1", flagHits[0].Id);

        var sampleHits = bm25.Search("sample payloads", 2);
        Assert.NotEmpty(sampleHits);
        Assert.Equal("p1", sampleHits[0].Id);

        // Asking with the owner's own name doesn't match unrelated passages just on the name.
        var nameTokens = Bm25Index.Tokenize("What did Alex Rivera build with feature flags?", "Alex Rivera", "Alex");
        Assert.DoesNotContain("alex", nameTokens);
        Assert.DoesNotContain("rivera", nameTokens);
        Assert.Contains("feature", nameTokens);
        Assert.Contains("flag", nameTokens);
    }

    [Fact]
    public void LeadFilter_MarginPruningDropsWeakTrailingNoiseWhileKeepingStrongMultiHits()
    {
        var filter = new LeadFilter(Show: 0.30f, Related: 0.70f, MarginRatio: 0.65f);

        var single = filter.Select([
            new(LeadKind.Project, "order-platform-migration", 0.92f),
            new(LeadKind.Project, "reporting-api", 0.38f),
            new(LeadKind.Skill, "Kubernetes", 0.31f),
        ]);
        Assert.Single(single);
        Assert.Equal("order-platform-migration", single[0].Id);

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
        var bm25 = new Bm25Index(PassageBuilder.BuildPlainPassages(sample), sample.Profile.Name);
        var coord = new RecordSearchCoordinator(queries, bm25);

        const string query = "C# and identity and access management";
        var baseline = queries.MatchRequirements([query]).Requirements.Single();
        var combined = coord.Find(query);

        Assert.Equal(JsonSerializer.Serialize(baseline), JsonSerializer.Serialize(combined.Direct));
        Assert.DoesNotContain(combined.Leads, l => l.Kind == LeadKind.Skill && l.Id == "C#");
    }

    [Fact]
    public async Task DetailChatRouter_EmitsIdsOnlyNoAuthorHeadingsAndSkipsPolicyAndSmallTalk()
    {
        var (kb, _) = ScaledPortfolio.Build(18);
        var factHeadingProject = kb.Projects[0] with
        {
            Story = "## Cut invoice errors by 40% for Fabrikam\n\nAdded deterministic Greek fallback font chains.",
        };
        var customKb = kb with { Projects = [factHeadingProject, .. kb.Projects.Skip(1)] };

        var bm25 = new Bm25Index(PassageBuilder.BuildPlainPassages(customKb), customKb.Profile.Name);
        var router = new DetailChatRouter(customKb, bm25, new LeadFilter(0.5f, 2.0f, 0.5f));

        var leadBlock = router.BuildLeadBlock("How was the Greek font issue fixed?");
        Assert.NotNull(leadBlock);
        Assert.Contains("invoice-pdf-rendering", leadBlock);
        // Neither author headings nor body facts may leak into the lead block.
        Assert.DoesNotContain("Cut invoice errors by 40%", leadBlock, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fallback font", leadBlock, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"section\"", leadBlock, StringComparison.OrdinalIgnoreCase);

        var sample = await LoadSampleAsync();
        var sampleRouter = new DetailChatRouter(sample, new Bm25Index(PassageBuilder.BuildPlainPassages(sample), sample.Profile.Name), new LeadFilter(0.1f, 0.5f, 0.5f));
        Assert.Empty(sampleRouter.GetLeads("Hi!"));
        Assert.Null(sampleRouter.BuildLeadBlock("What salary does Jordan expect?"));
    }

    [Fact]
    public async Task AnswerVisitorQuestion_WithDetailLeads_EnforcesEvidenceGateAndFallsBackOnSearchError()
    {
        var (kb, _) = ScaledPortfolio.Build(18);
        var bm25 = new Bm25Index(PassageBuilder.BuildPlainPassages(kb), kb.Profile.Name);
        var router = new DetailChatRouter(kb, bm25, new LeadFilter(1.0f, 3.0f, 0.5f));

        const string question = "How was the Greek font rendering issue fixed in customer documents?";
        var leadOnly = router.BuildLeadBlock(question);
        Assert.NotNull(leadOnly);

        // 1. Model answering without calling get_project is still rejected by #140's EvidenceCheck.
        var unbackedModel = new ScriptedModel(
            new ChatModelReply(
                [new ToolCallContent("c1", RecordToolText.CheckQuestion, JsonDocument.Parse($"{{\"question\":\"{question}\"}}").RootElement)],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            new ChatModelReply(
                [new TextContent("Jordan added a deterministic Greek fallback font chain in the invoice rendering worker.")],
                ChatStopReason.Finished,
                ChatUsage.None));

        var unbackedAnswer = await RunChatAsync(kb, unbackedModel, leadOnly, question);
        Assert.Equal(kb.Policy.UnknownAnswer, unbackedAnswer.Answer);
        Assert.Empty(unbackedAnswer.Sources);

        // 2. Model following the lead to get_project returns full detail and cites the project.
        var backedModel = new ScriptedModel(
            new ChatModelReply(
                [
                    new ToolCallContent("c1", RecordToolText.CheckQuestion, JsonDocument.Parse($"{{\"question\":\"{question}\"}}").RootElement),
                    new ToolCallContent("c2", RecordToolText.GetProject, JsonDocument.Parse("{\"idOrTitle\":\"invoice-pdf-rendering\"}").RootElement),
                ],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            new ChatModelReply(
                [new TextContent("Jordan fixed missing Greek glyphs on VAT summaries by adding a deterministic Greek fallback font chain in the rendering worker, automated glyph-coverage checks in CI, and embedded font-subset caching.")],
                ChatStopReason.Finished,
                ChatUsage.None));

        var backedAnswer = await RunChatAsync(kb, backedModel, leadOnly, question);
        Assert.Contains("Greek fallback font chain", backedAnswer.Answer);
        Assert.Contains(backedAnswer.Sources, s => s.Anchor == "project-invoice-pdf-rendering");

        // 3. Runtime search failure falls back to no leads and still lets chat answer normally.
        var failingRouter = new DetailChatRouter(kb, new ThrowingRetriever(), new LeadFilter(0.1f, 0.5f, 0.5f));
        var fallbackLead = failingRouter.BuildLeadBlock(question);
        Assert.Null(fallbackLead);

        var recoveredModel = new ScriptedModel(
            new ChatModelReply(
                [
                    new ToolCallContent("c1", RecordToolText.CheckQuestion, JsonDocument.Parse($"{{\"question\":\"{question}\"}}").RootElement),
                    new ToolCallContent("c2", RecordToolText.GetProject, JsonDocument.Parse("{\"idOrTitle\":\"invoice-pdf-rendering\"}").RootElement),
                ],
                ChatStopReason.ToolCalls,
                ChatUsage.None),
            new ChatModelReply(
                [new TextContent("Jordan added a deterministic Greek fallback font chain in the rendering worker.")],
                ChatStopReason.Finished,
                ChatUsage.None));

        var fallbackAnswer = await RunChatAsync(kb, recoveredModel, fallbackLead, question);
        Assert.Contains("Greek fallback font chain", fallbackAnswer.Answer);
    }

    [Fact]
    public void TryLoad_HandlesMissingAndDamagedFilesGracefully()
    {
        Assert.Null(OnnxBiEncoder.TryLoad(new("missing", "artifacts/does-not-exist.onnx", "artifacts/missing.txt", PoolingMode.Mean, 128)));
        Assert.Null(OnnxCrossEncoder.TryLoad(new("missing", "artifacts/does-not-exist.onnx", "artifacts/missing.txt", 256)));

        // Damaged vocabulary file triggers ArgumentException inside BertTokenizer.Create; TryLoad must return null.
        var tempDir = Path.Combine(Path.GetTempPath(), $"onrecord-bad-vocab-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var badOnnx = Path.Combine(tempDir, "bad.onnx");
            var badVocab = Path.Combine(tempDir, "bad.vocab.txt");
            File.WriteAllText(badOnnx, "not-an-onnx-model");
            File.WriteAllText(badVocab, "not\na\nvalid\nbert\nvocab\n");

            Assert.Null(OnnxBiEncoder.TryLoad(new("damaged", badOnnx, badVocab, PoolingMode.Mean, 128)));
            Assert.Null(OnnxCrossEncoder.TryLoad(new("damaged", badOnnx, badVocab, 256)));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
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
        Assert.Equal(42, cases.Length); // 16 direct + 16 paraphrased + 10 unsupported
    }

    private static Task<ChatAnswer> RunChatAsync(KnowledgeBase kb, IChatModel model, string? extraInstructions, string question)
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

    private sealed class ThrowingRetriever : IRecordRetriever
    {
        public string Name => "Throwing";
        public IReadOnlyList<RetrievalLead> Search(string query, int limit) =>
            throw new TimeoutException("Simulated inference timeout");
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
