using System.Diagnostics;
using System.Globalization;
using OnRecord.Application.Queries;
using OnRecord.Domain.Knowledge;
using OnRecord.Infrastructure.Knowledge;

namespace OnRecord.LocalAi;

internal sealed record CaseRow(string Split, string Kind, string[] Expected, string Text)
{
    public static CaseRow Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length != 4 || parts[0] is not ("dev" or "test") ||
            parts[1] is not ("exact" or "related" or "closest" or "none") ||
            (parts[1] == "none") != (parts[2] == "") || string.IsNullOrWhiteSpace(parts[3]))
        {
            throw new InvalidDataException($"Malformed case row: {line}");
        }

        return new(parts[0], parts[1], parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries), parts[3]);
    }
}

internal sealed record CaseTrial(CaseRow Case, CombinedRetrieval Result)
{
    public bool DirectHit => Result.Direct.Skills.Any(s => Case.Expected.Contains(s.Name, StringComparer.Ordinal));

    public bool Found(LeadFilter filter, int limit = 3) =>
        DirectHit || filter.Select(Result.Leads, limit).Any(h => Case.Expected.Contains(h.Id, StringComparer.Ordinal));

    public bool FoundRaw(int limit = 3) =>
        DirectHit || Result.Leads.Take(limit).Any(h => Case.Expected.Contains(h.Id, StringComparer.Ordinal));

    public bool Top1(LeadFilter filter)
    {
        if (DirectHit)
        {
            return true;
        }

        var selected = filter.Select(Result.Leads, 1);
        return selected.Length > 0 && Case.Expected.Contains(selected[0].Id, StringComparer.Ordinal);
    }

    public bool Suggested(LeadFilter filter) => filter.Select(Result.Leads, 3).Length > 0;

    public int Extra(LeadFilter filter) =>
        filter.Select(Result.Leads, 3).Count(h => !Case.Expected.Contains(h.Id, StringComparer.Ordinal));
}

internal static class Calibrator
{
    /// <summary>
    /// Fits (Show, Related, MarginRatio) strictly on the <c>dev</c> split, using the #137 ≤20% false-positive ceiling
    /// on <c>none</c> cases. Run with identical <paramref name="allowMarginPruning"/> across all compared methods
    /// so pruning gains are separated cleanly from retrieval-model gains.
    /// </summary>
    public static LeadFilter Fit(IEnumerable<CaseTrial> trials, bool allowMarginPruning)
    {
        var dev = trials.Where(t => t.Case.Split == "dev" && t.Case.Kind != "exact").ToArray();
        var none = dev.Where(t => t.Case.Kind == "none").ToArray();
        var near = dev.Where(t => t.Case.Kind == "closest").ToArray();

        var maxScore = dev.SelectMany(t => t.Result.Leads).Select(l => l.Score).DefaultIfEmpty(1f).Max();
        var grid = maxScore <= 1.05f
            ? Enumerable.Range(0, 102).Select(i => i / 100f).ToArray()
            : Enumerable.Range(0, 102).Select(i => (i / 100f) * maxScore).ToArray();

        var margins = allowMarginPruning ? new[] { 0.0f, 0.35f, 0.50f, 0.65f, 0.75f } : new[] { 0.0f };
        var bestShow = (Show: grid[^1], Margin: 0f, Found: -1, Extra: int.MaxValue, NoneFp: int.MaxValue);

        foreach (var c in grid)
        {
            var probe = new LeadFilter(c, c, 0f);
            int noneFp = none.Count(t => t.Suggested(probe));
            if (noneFp * 5 > none.Length)
            {
                continue;
            }

            foreach (var m in margins)
            {
                var candidate = new LeadFilter(c, c, m);
                int found = dev.Count(t => t.Found(candidate));
                int extra = dev.Sum(t => t.Extra(candidate));
                if (found > bestShow.Found
                    || (found == bestShow.Found && extra < bestShow.Extra)
                    || (found == bestShow.Found && extra == bestShow.Extra && noneFp < bestShow.NoneFp)
                    || (found == bestShow.Found && extra == bestShow.Extra && noneFp == bestShow.NoneFp && c > bestShow.Show))
                {
                    bestShow = (c, m, found, extra, noneFp);
                }
            }
        }

        var strong = grid
            .Where(c => c >= bestShow.Show)
            .Where(c =>
            {
                var f = new LeadFilter(c, c, bestShow.Margin);
                return !none.Any(t => t.Suggested(f)) && near.Count(t => t.Suggested(f)) * 10 <= near.Length;
            })
            .OrderByDescending(c => dev.Count(t => t.Found(new LeadFilter(c, c, bestShow.Margin))))
            .ThenByDescending(c => c)
            .FirstOrDefault(grid[^1]);

        return new(bestShow.Show, strong, bestShow.Margin);
    }
}

internal static class BenchmarkSuite
{
    internal sealed record MethodSetup(string Name, IRecordRetriever? Retriever, float ModelDiskMb);

    public static async Task RunAllAsync(string baseDir)
    {
        var samplePath = Path.GetFullPath(Path.Combine(baseDir, "../../examples/jordan-sample"));
        var knowledge = await new FileKnowledgeStore(samplePath).LoadAsync();
        var queries = new RecordQueries(knowledge);
        var cases = File.ReadLines(Path.Combine(baseDir, "cases.psv")).Skip(1).Select(CaseRow.Parse).ToArray();
        var phase2Rows = File.ReadLines(Path.Combine(baseDir, "phase2.psv")).Skip(1)
            .Select((line, idx) =>
            {
                var p = line.Split('|');
                return (Id: $"Q{idx + 1:D2}", Group: p[0], Question: p[1], Minimum: p[2]);
            }).ToArray();

        string Art(string file) => Path.Combine(baseDir, "artifacts", file);
        float SizeMb(params string[] files) => files.Sum(f => File.Exists(Art(f)) ? new FileInfo(Art(f)).Length / (1024f * 1024f) : 0f);

        using var miniFp32 = new OnnxBiEncoder(new("MiniLM FP32", Art("mini-fp32.onnx"), Art("mini-fp32.vocab.txt"), PoolingMode.Mean, 128));
        using var bgeFp32 = new OnnxBiEncoder(new("BGE FP32", Art("bge-fp32.onnx"), Art("bge-fp32.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
        using var miniInt8 = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
        using var bgeInt8 = new OnnxBiEncoder(new("BGE INT8", Art("bge-int8.onnx"), Art("bge-int8.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
        using var rerankL6 = new OnnxCrossEncoder(new("ms-marco-MiniLM-L-6-v2 INT8", Art("rerank-l6-int8.onnx"), Art("rerank-l6-int8.vocab.txt"), 256));
        using var rerankL12 = new OnnxCrossEncoder(new("ms-marco-MiniLM-L-12-v2 INT8", Art("rerank-l12-int8.onnx"), Art("rerank-l12-int8.vocab.txt"), 256));

        // Build BOTH plain token-split passages and contextual token-split passages using MiniLM's real tokenizer.
        var plainPassages = PassageBuilder.BuildPlainPassages(knowledge, miniInt8.CountTokens, maxTokens: 120);
        var contextualPassages = PassageBuilder.BuildContextualPassages(knowledge, miniInt8.CountTokens, maxTokens: 120);

        var wordOverlap = new WordOverlapIndex(plainPassages);
        var bm25Plain = new Bm25Index(plainPassages, knowledge.Profile.Name, "BM25 (plain)");
        var bm25Ctx = new Bm25Index(contextualPassages, knowledge.Profile.Name, "BM25 (contextual)");

        var denseMiniFp32Plain = new DensePassageIndex(plainPassages, miniFp32, "MiniLM FP32 (plain)");
        var denseMiniFp32Ctx = new DensePassageIndex(contextualPassages, miniFp32, "MiniLM FP32 (contextual)");
        var denseBgeFp32Plain = new DensePassageIndex(plainPassages, bgeFp32, "BGE FP32 (plain)");
        var denseMiniInt8Plain = new DensePassageIndex(plainPassages, miniInt8, "MiniLM INT8 (plain)");
        var denseMiniInt8Ctx = new DensePassageIndex(contextualPassages, miniInt8, "MiniLM INT8 (contextual)");
        var denseBgeInt8Plain = new DensePassageIndex(plainPassages, bgeInt8, "BGE INT8 (plain)");

        var hybridPlain = new ScoreHybridRetriever(plainPassages, bm25Plain, denseMiniInt8Plain, "Hybrid INT8 (plain)");
        var hybridCtx = new ScoreHybridRetriever(contextualPassages, bm25Ctx, denseMiniInt8Ctx, "Hybrid INT8 (contextual)");
        var hybridBgePlain = new ScoreHybridRetriever(plainPassages, bm25Plain, denseBgeInt8Plain, "Hybrid BGE-INT8 (plain)");

        var rerankL6PurePlain = new TwoStageRetriever(plainPassages, hybridPlain, rerankL6, "2-Stage Rerank-L6 Pure (plain)", rerankCandidates: 6, stage1Blend: 0.0f);
        var twoStageL6Plain = new TwoStageRetriever(plainPassages, hybridPlain, rerankL6, "2-Stage MiniLM-INT8 + L6 (plain)", rerankCandidates: 6, stage1Blend: 0.45f);
        var twoStageL6Ctx = new TwoStageRetriever(contextualPassages, hybridCtx, rerankL6, "2-Stage MiniLM-INT8 + L6 (contextual)", rerankCandidates: 6, stage1Blend: 0.45f);
        var twoStageL12Plain = new TwoStageRetriever(plainPassages, hybridPlain, rerankL12, "2-Stage MiniLM-INT8 + L12 (plain)", rerankCandidates: 6, stage1Blend: 0.45f);
        var twoStageBgeL6Plain = new TwoStageRetriever(plainPassages, hybridBgePlain, rerankL6, "2-Stage BGE-INT8 + L6 (plain)", rerankCandidates: 6, stage1Blend: 0.45f);

        MethodSetup[] methods =
        [
            new("Direct (RecordQueries)", null, 0f),
            new("Word Overlap (plain)", wordOverlap, 0f),
            new("BM25 (plain)", bm25Plain, 0f),
            new("BM25 (contextual)", bm25Ctx, 0f),
            new("MiniLM FP32 (plain)", denseMiniFp32Plain, SizeMb("mini-fp32.onnx")),
            new("MiniLM FP32 (contextual)", denseMiniFp32Ctx, SizeMb("mini-fp32.onnx")),
            new("BGE FP32 (plain)", denseBgeFp32Plain, SizeMb("bge-fp32.onnx")),
            new("MiniLM INT8 (plain)", denseMiniInt8Plain, SizeMb("mini-int8.onnx")),
            new("MiniLM INT8 (contextual)", denseMiniInt8Ctx, SizeMb("mini-int8.onnx")),
            new("Hybrid INT8 (plain)", hybridPlain, SizeMb("mini-int8.onnx")),
            new("Hybrid INT8 (contextual)", hybridCtx, SizeMb("mini-int8.onnx")),
            new("2-Stage Rerank-L6 Pure (plain)", rerankL6PurePlain, SizeMb("mini-int8.onnx", "rerank-l6-int8.onnx")),
            new("2-Stage MiniLM-INT8 + L6 (plain)", twoStageL6Plain, SizeMb("mini-int8.onnx", "rerank-l6-int8.onnx")),
            new("2-Stage MiniLM-INT8 + L6 (contextual)", twoStageL6Ctx, SizeMb("mini-int8.onnx", "rerank-l6-int8.onnx")),
            new("2-Stage MiniLM-INT8 + L12 (plain)", twoStageL12Plain, SizeMb("mini-int8.onnx", "rerank-l12-int8.onnx")),
            new("2-Stage BGE-INT8 + L6 (plain)", twoStageBgeL6Plain, SizeMb("bge-int8.onnx", "rerank-l6-int8.onnx")),
        ];

        // Evaluate EVERY method under BOTH equal flat-cutoff (no margin) and equal margin-pruning regimes.
        var flatFilters = new Dictionary<string, LeadFilter>();
        var prunedFilters = new Dictionary<string, LeadFilter>();

        foreach (var pruning in new[] { false, true })
        {
            Console.WriteLine("====================================================================================");
            Console.WriteLine(pruning
                ? "SUITE 1B: Published 102-Case Benchmark — ALL methods WITH equal margin pruning"
                : "SUITE 1A: Published 102-Case Benchmark — ALL methods WITHOUT margin pruning (flat cutoff)");
            Console.WriteLine("====================================================================================");
            Console.WriteLine("| Method | Disk MB | Cutoff / Margin | Exact | Rel | Close | None FP | Top-1 (20 pos) | Raw Top-3 (20 pos) | Avg Extra |");
            Console.WriteLine("| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

            foreach (var m in methods)
            {
                var coord = new RecordSearchCoordinator(queries, m.Retriever);
                var allTrials = cases.Select(c => new CaseTrial(c, coord.Find(c.Text))).ToArray();
                var filter = m.Retriever is null ? new LeadFilter(1f, 1f, 0f) : Calibrator.Fit(allTrials, pruning);
                if (pruning)
                {
                    prunedFilters[m.Name] = filter;
                }
                else
                {
                    flatFilters[m.Name] = filter;
                }

                var test = allTrials.Where(t => t.Case.Split == "test").ToArray();
                int exact = test.Count(t => t.Case.Kind == "exact" && t.Found(filter));
                int rel = test.Count(t => t.Case.Kind == "related" && t.Found(filter));
                int close = test.Count(t => t.Case.Kind == "closest" && t.Found(filter));
                int noneFp = test.Count(t => t.Case.Kind == "none" && t.Suggested(filter));
                var pos = test.Where(t => t.Case.Kind is "related" or "closest").ToArray();
                int top1 = pos.Count(t => t.Top1(filter));
                int rawTop3 = pos.Count(t => t.FoundRaw(3));
                double avgExtra = test.Average(t => t.Extra(filter));

                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {m.Name} | {m.ModelDiskMb:F0} | {filter.Show:F2} / {filter.MarginRatio:F2} | {exact}/4 | {rel}/10 | {close}/10 | {noneFp}/10 | {top1}/20 | {rawTop3}/20 | {avgExtra:F2} |"));
            }

            Console.WriteLine();
        }

        Console.WriteLine("====================================================================================");
        Console.WriteLine("SUITE 2: Published 60 Chat Questions (phase2.psv) — Equal Margin Pruning vs Flat");
        Console.WriteLine("====================================================================================");
        var projectTruth = new Dictionary<string, string>
        {
            ["Q18"] = "order-platform-migration",
            ["Q21"] = "reporting-api",
            ["Q22"] = "order-platform-migration",
            ["Q23"] = "tenant-authorization",
            ["Q24"] = "order-platform-migration",
            ["Q25"] = "reporting-api",
            ["Q26"] = "tenant-authorization",
            ["Q27"] = "order-platform-migration",
            ["Q28"] = "reporting-api",
            ["Q29"] = "tenant-authorization",
            ["Q30"] = "order-platform-migration",
        };

        Console.WriteLine("| Method | Flat Q21-30 Top-1/In | Pruned Q21-30 Top-1/In | Q18 (Flags) | Flat/Pruned Leads/Q | Pruned Unsup FP (Q51-60) |");
        Console.WriteLine("| --- | --- | --- | --- | --- | ---: |");

        foreach (var m in methods.Where(x => x.Retriever is not null))
        {
            var rFlat = EvalPhase2(knowledge, m.Retriever!, flatFilters[m.Name], phase2Rows, projectTruth);
            var rPruned = EvalPhase2(knowledge, m.Retriever!, prunedFilters[m.Name], phase2Rows, projectTruth);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"| {m.Name} | {rFlat.Top1}/10 · {rFlat.InLeads}/10 | {rPruned.Top1}/10 · {rPruned.InLeads}/10 | {(rPruned.Q18Hit ? "HIT" : "miss")} | {rFlat.AvgLeads:F2} / {rPruned.AvgLeads:F2} | {rPruned.UnsupFp}/10 |"));
        }

        Console.WriteLine();
        Console.WriteLine("====================================================================================");
        Console.WriteLine("SUITE 3: Scaled Fictional Portfolios (18 & 100 Projects, Varied Distractors + Paraphrases)");
        Console.WriteLine("====================================================================================");

        foreach (var size in new[] { 18, 100 })
        {
            var (scaledKb, scaledCases) = ScaledPortfolio.Build(size);
            var sPlain = PassageBuilder.BuildPlainPassages(scaledKb, miniInt8.CountTokens, maxTokens: 120);

            var sWord = new WordOverlapIndex(sPlain);
            var sBm25 = new Bm25Index(sPlain, scaledKb.Profile.Name, "BM25 (plain)");
            var sMiniFp32 = new DensePassageIndex(sPlain, miniFp32, "MiniLM FP32 (plain)");
            var sMiniInt8 = new DensePassageIndex(sPlain, miniInt8, "MiniLM INT8 (plain)");
            var sHybrid = new ScoreHybridRetriever(sPlain, sBm25, sMiniInt8, "Hybrid INT8 (plain)");
            var sTwoL6 = new TwoStageRetriever(sPlain, sHybrid, rerankL6, "2-Stage MiniLM-INT8 + L6 (plain)", rerankCandidates: 6, stage1Blend: 0.45f);
            var sTwoL12 = new TwoStageRetriever(sPlain, sHybrid, rerankL12, "2-Stage MiniLM-INT8 + L12 (plain)", rerankCandidates: 6, stage1Blend: 0.45f);

            (string Name, IRecordRetriever Retriever)[] scaledMethods =
            [
                ("Word Overlap (plain)", sWord),
                ("BM25 (plain)", sBm25),
                ("MiniLM FP32 (plain)", sMiniFp32),
                ("MiniLM INT8 (plain)", sMiniInt8),
                ("Hybrid INT8 (plain)", sHybrid),
                ("2-Stage MiniLM-INT8 + L6 (plain)", sTwoL6),
                ("2-Stage MiniLM-INT8 + L12 (plain)", sTwoL12),
            ];

            Console.WriteLine($"--- Portfolio Size: {size} Projects ({sPlain.Length} plain token-split passages) ---");
            Console.WriteLine("| Method | Direct Top-1/In (/16) | Paraphrased Top-1/In (/16) | Extra Flat / Pruned | Neg FP Flat / Pruned (/10) | Query p50/p95 (ms) |");
            Console.WriteLine("| --- | --- | --- | --- | --- | ---: |");

            var directCases = scaledCases.Where(c => c.Kind == "direct-detail").ToArray();
            var paraCases = scaledCases.Where(c => c.Kind == "paraphrased-detail").ToArray();
            var negCases = scaledCases.Where(c => c.Kind == "unsupported").ToArray();

            foreach (var (name, retriever) in scaledMethods)
            {
                var fFlat = flatFilters[name];
                var fPruned = prunedFilters[name];
                _ = retriever.Search(directCases[0].Question, 3);

                var latencies = new List<double>();
                int dTop1 = 0, dIn = 0, pTop1 = 0, pIn = 0;
                int extraFlat = 0, extraPruned = 0, negFlat = 0, negPruned = 0;

                foreach (var c in directCases)
                {
                    var sw = Stopwatch.StartNew();
                    var raw = retriever.Search(c.Question, 3);
                    sw.Stop();
                    latencies.Add(sw.Elapsed.TotalMilliseconds);

                    var selPruned = fPruned.Select(raw, 3);
                    var selFlat = fFlat.Select(raw, 3);
                    var projIds = selPruned.Where(l => l.Kind == LeadKind.Project).Select(l => l.Id).ToArray();
                    if (projIds.Length > 0 && projIds[0] == c.ExpectedProjectId) dTop1++;
                    if (projIds.Contains(c.ExpectedProjectId, StringComparer.Ordinal)) dIn++;
                    extraFlat += selFlat.Count(l => l.Kind != LeadKind.Project || l.Id != c.ExpectedProjectId);
                    extraPruned += selPruned.Count(l => l.Kind != LeadKind.Project || l.Id != c.ExpectedProjectId);
                }

                foreach (var c in paraCases)
                {
                    var sw = Stopwatch.StartNew();
                    var raw = retriever.Search(c.Question, 3);
                    sw.Stop();
                    latencies.Add(sw.Elapsed.TotalMilliseconds);

                    var selPruned = fPruned.Select(raw, 3);
                    var selFlat = fFlat.Select(raw, 3);
                    var projIds = selPruned.Where(l => l.Kind == LeadKind.Project).Select(l => l.Id).ToArray();
                    if (projIds.Length > 0 && projIds[0] == c.ExpectedProjectId) pTop1++;
                    if (projIds.Contains(c.ExpectedProjectId, StringComparer.Ordinal)) pIn++;
                    extraFlat += selFlat.Count(l => l.Kind != LeadKind.Project || l.Id != c.ExpectedProjectId);
                    extraPruned += selPruned.Count(l => l.Kind != LeadKind.Project || l.Id != c.ExpectedProjectId);
                }

                foreach (var c in negCases)
                {
                    var sw = Stopwatch.StartNew();
                    var raw = retriever.Search(c.Question, 3);
                    sw.Stop();
                    latencies.Add(sw.Elapsed.TotalMilliseconds);

                    if (fFlat.Select(raw, 3).Length > 0) negFlat++;
                    if (fPruned.Select(raw, 3).Length > 0) negPruned++;
                }

                latencies.Sort();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {name} | {dTop1}/16 · {dIn}/16 | {pTop1}/16 · {pIn}/16 | {extraFlat / 32.0:F2} / {extraPruned / 32.0:F2} | {negFlat}/10 / {negPruned}/10 | {Percentile(latencies, 0.50):F2} / {Percentile(latencies, 0.95):F2} |"));
            }
        }
    }

    private static (int Top1, int InLeads, bool Q18Hit, double AvgLeads, int UnsupFp) EvalPhase2(
        KnowledgeBase knowledge,
        IRecordRetriever retriever,
        LeadFilter filter,
        (string Id, string Group, string Question, string Minimum)[] rows,
        Dictionary<string, string> truth)
    {
        var router = new DetailChatRouter(knowledge, retriever, filter);
        int top1 = 0, inLeads = 0, q21Leads = 0, unsupFp = 0;
        bool q18Hit = false;

        foreach (var row in rows)
        {
            var leads = router.GetLeads(row.Question);
            if (row.Id == "Q18")
            {
                q18Hit = leads.Any(l => l.Kind == LeadKind.Project && l.Id == truth["Q18"]);
            }

            if (row.Group == "project")
            {
                q21Leads += leads.Length;
                var expected = truth[row.Id];
                var projLeads = leads.Where(l => l.Kind == LeadKind.Project).ToArray();
                if (projLeads.Length > 0 && projLeads[0].Id == expected) top1++;
                if (projLeads.Any(l => l.Id == expected)) inLeads++;
            }
            else if (row.Group == "unsupported" && leads.Length > 0)
            {
                unsupFp++;
            }
        }

        return (top1, inLeads, q18Hit, q21Leads / 10.0, unsupFp);
    }

    public static async Task RunResourceBenchAsync(string baseDir, string mode)
    {
        var samplePath = Path.GetFullPath(Path.Combine(baseDir, "../../examples/jordan-sample"));
        var knowledge = await new FileKnowledgeStore(samplePath).LoadAsync();
        string Art(string file) => Path.Combine(baseDir, "artifacts", file);

        var swLoad = Stopwatch.StartNew();
        IRecordRetriever retriever;
        IDisposable? d1 = null;
        IDisposable? d2 = null;
        var swIndex = new Stopwatch();

        switch (mode)
        {
            case "bm25":
            {
                swLoad.Stop();
                swIndex.Start();
                retriever = new Bm25Index(PassageBuilder.BuildPlainPassages(knowledge), knowledge.Profile.Name);
                swIndex.Stop();
                break;
            }
            case "mini-fp32":
            {
                var enc = new OnnxBiEncoder(new("MiniLM FP32", Art("mini-fp32.onnx"), Art("mini-fp32.vocab.txt"), PoolingMode.Mean, 128));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                retriever = new DensePassageIndex(PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120), enc);
                swIndex.Stop();
                break;
            }
            case "bge-fp32":
            {
                var enc = new OnnxBiEncoder(new("BGE FP32", Art("bge-fp32.onnx"), Art("bge-fp32.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                retriever = new DensePassageIndex(PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120), enc);
                swIndex.Stop();
                break;
            }
            case "mini-int8":
            {
                var enc = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                retriever = new DensePassageIndex(PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120), enc);
                swIndex.Stop();
                break;
            }
            case "hybrid-int8":
            {
                var enc = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                var passages = PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120);
                retriever = new ScoreHybridRetriever(passages, new Bm25Index(passages, knowledge.Profile.Name), new DensePassageIndex(passages, enc), "Hybrid INT8");
                swIndex.Stop();
                break;
            }
            case "two-stage-l6":
            {
                var enc = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
                var rerank = new OnnxCrossEncoder(new("Rerank L6 INT8", Art("rerank-l6-int8.onnx"), Art("rerank-l6-int8.vocab.txt"), 256));
                d1 = enc;
                d2 = rerank;
                swLoad.Stop();
                swIndex.Start();
                var passages = PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120);
                var hybrid = new ScoreHybridRetriever(passages, new Bm25Index(passages, knowledge.Profile.Name), new DensePassageIndex(passages, enc), "Hybrid INT8");
                retriever = new TwoStageRetriever(passages, hybrid, rerank, "2-Stage L6 INT8", rerankCandidates: 6, stage1Blend: 0.45f);
                swIndex.Stop();
                break;
            }
            case "two-stage-l12":
            {
                var enc = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
                var rerank = new OnnxCrossEncoder(new("Rerank L12 INT8", Art("rerank-l12-int8.onnx"), Art("rerank-l12-int8.vocab.txt"), 256));
                d1 = enc;
                d2 = rerank;
                swLoad.Stop();
                swIndex.Start();
                var passages = PassageBuilder.BuildPlainPassages(knowledge, enc.CountTokens, 120);
                var hybrid = new ScoreHybridRetriever(passages, new Bm25Index(passages, knowledge.Profile.Name), new DensePassageIndex(passages, enc), "Hybrid INT8");
                retriever = new TwoStageRetriever(passages, hybrid, rerank, "2-Stage L12 INT8", rerankCandidates: 6, stage1Blend: 0.45f);
                swIndex.Stop();
                break;
            }
            default:
                throw new ArgumentException($"Unknown resource mode: {mode}");
        }

        try
        {
            const string singleQuery = "C# and identity and access management";
            string[] nineLines =
            [
                "5+ years of backend development in C# and .NET",
                "Azure SQL or SQL Server, including schema changes on live systems",
                "Single sign-on with OAuth or OpenID Connect",
                "Mentoring developers and setting technical direction",
                "Kafka or another message broker",
                "Clear written communication",
                "Clean Architecture or domain-driven design",
                "Kubernetes",
                "Terraform",
            ];

            _ = retriever.Search(singleQuery, 3);

            var singleTimes = new List<double>(50);
            for (var i = 0; i < 50; i++)
            {
                var sw = Stopwatch.StartNew();
                _ = retriever.Search(singleQuery, 3);
                sw.Stop();
                singleTimes.Add(sw.Elapsed.TotalMilliseconds);
            }

            var nineTimes = new List<double>(25);
            for (var i = 0; i < 25; i++)
            {
                var sw = Stopwatch.StartNew();
                foreach (var line in nineLines)
                {
                    _ = retriever.Search(line, 3);
                }

                sw.Stop();
                nineTimes.Add(sw.Elapsed.TotalMilliseconds);
            }

            singleTimes.Sort();
            nineTimes.Sort();

            long peakKb = ReadVmHwmKb();
            double peakMib = peakKb > 0 ? peakKb / 1024.0 : Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"| {mode} | {swLoad.Elapsed.TotalMilliseconds:F0} + {swIndex.Elapsed.TotalMilliseconds:F0} | {Percentile(singleTimes, 0.50):F2} / {Percentile(singleTimes, 0.95):F2} | {Percentile(nineTimes, 0.50):F2} / {Percentile(nineTimes, 0.95):F2} | {peakMib:F0} |"));
        }
        finally
        {
            d1?.Dispose();
            d2?.Dispose();
        }
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        int idx = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[idx];
    }

    private static long ReadVmHwmKb()
    {
        if (!File.Exists("/proc/self/status"))
        {
            return 0;
        }

        foreach (var line in File.ReadLines("/proc/self/status"))
        {
            if (line.StartsWith("VmHWM:", StringComparison.Ordinal))
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var kb))
                {
                    return kb;
                }
            }
        }

        return 0;
    }
}
