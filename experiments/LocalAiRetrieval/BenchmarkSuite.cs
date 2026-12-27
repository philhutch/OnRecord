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
    /// Fits (Show, Related, MarginRatio) strictly on the <c>dev</c> split, using the exact same false-positive ceiling
    /// as Codex (≤20% on <c>none</c>) while also tuning relative margin pruning to cut trailing noise.
    /// </summary>
    public static LeadFilter Fit(IEnumerable<CaseTrial> trials, bool allowMarginPruning)
    {
        var dev = trials.Where(t => t.Case.Split == "dev" && t.Case.Kind != "exact").ToArray();
        var none = dev.Where(t => t.Case.Kind == "none").ToArray();
        var near = dev.Where(t => t.Case.Kind == "closest").ToArray();

        // Build adaptive candidate thresholds spanning the observed score distribution (works for both cosine and BM25/sigmoid).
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
    internal sealed record MethodSetup(string Name, IRecordRetriever? Retriever, bool AllowMarginPruning, float ModelDiskMb);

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

        var codexPassages = ContextualChunker.BuildCodexPassages(knowledge);
        var contextualPassages = ContextualChunker.BuildContextualPassages(knowledge);

        using var miniFp32 = new OnnxBiEncoder(new("Codex MiniLM FP32", Art("mini-fp32.onnx"), Art("mini-fp32.vocab.txt"), PoolingMode.Mean, 128));
        using var bgeFp32 = new OnnxBiEncoder(new("Codex BGE FP32", Art("bge-fp32.onnx"), Art("bge-fp32.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
        using var miniInt8 = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
        using var bgeInt8 = new OnnxBiEncoder(new("BGE INT8", Art("bge-int8.onnx"), Art("bge-int8.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
        using var rerankL6 = new OnnxCrossEncoder(new("ms-marco-MiniLM-L-6-v2 INT8", Art("rerank-l6-int8.onnx"), Art("rerank-l6-int8.vocab.txt"), 256));
        using var rerankL12 = new OnnxCrossEncoder(new("ms-marco-MiniLM-L-12-v2 INT8", Art("rerank-l12-int8.onnx"), Art("rerank-l12-int8.vocab.txt"), 256));

        var bm25 = new Bm25Index(contextualPassages, "Contextual BM25");
        var codexWord = new CodexWordOverlapIndex(codexPassages);
        var denseMiniFp32 = new DensePassageIndex(codexPassages, miniFp32, "Codex MiniLM FP32");
        var denseBgeFp32 = new DensePassageIndex(codexPassages, bgeFp32, "Codex BGE FP32");
        var denseMiniInt8 = new DensePassageIndex(contextualPassages, miniInt8, "Contextual MiniLM INT8");
        var denseBgeInt8 = new DensePassageIndex(contextualPassages, bgeInt8, "Contextual BGE INT8");

        var scoreHybrid = new ScoreHybridRetriever(contextualPassages, bm25, denseMiniInt8, "Hybrid (BM25+MiniLM-INT8)");
        var scoreHybridBge = new ScoreHybridRetriever(contextualPassages, bm25, denseBgeInt8, "Hybrid (BM25+BGE-INT8)");
        var twoStageL6Pure = new TwoStageRetriever(contextualPassages, scoreHybrid, rerankL6, "2-Stage Rerank-L6 Pure", rerankCandidates: 6, stage1Blend: 0.0f);
        var twoStageL6 = new TwoStageRetriever(contextualPassages, scoreHybrid, rerankL6, "2-Stage MiniLM-INT8 + Rerank-L6", rerankCandidates: 6, stage1Blend: 0.45f);
        var twoStageL12 = new TwoStageRetriever(contextualPassages, scoreHybrid, rerankL12, "2-Stage MiniLM-INT8 + Rerank-L12", rerankCandidates: 6, stage1Blend: 0.45f);
        var twoStageBgeL6 = new TwoStageRetriever(contextualPassages, scoreHybridBge, rerankL6, "2-Stage BGE-INT8 + Rerank-L6", rerankCandidates: 6, stage1Blend: 0.45f);

        MethodSetup[] methods =
        [
            new("Direct (RecordQueries)", null, false, 0f),
            new("Codex Word Overlap", codexWord, false, 0f),
            new("Codex MiniLM FP32", denseMiniFp32, false, SizeMb("mini-fp32.onnx")),
            new("Codex BGE FP32", denseBgeFp32, false, SizeMb("bge-fp32.onnx")),
            new("Contextual BM25", bm25, true, 0f),
            new("Contextual MiniLM INT8", denseMiniInt8, true, SizeMb("mini-int8.onnx")),
            new("Hybrid (BM25+MiniLM-INT8)", scoreHybrid, true, SizeMb("mini-int8.onnx")),
            new("2-Stage Rerank-L6 Pure", twoStageL6Pure, true, SizeMb("mini-int8.onnx", "rerank-l6-int8.onnx")),
            new("2-Stage MiniLM-INT8 + Rerank-L6", twoStageL6, true, SizeMb("mini-int8.onnx", "rerank-l6-int8.onnx")),
            new("2-Stage MiniLM-INT8 + Rerank-L12", twoStageL12, true, SizeMb("mini-int8.onnx", "rerank-l12-int8.onnx")),
            new("2-Stage BGE-INT8 + Rerank-L6", twoStageBgeL6, true, SizeMb("bge-int8.onnx", "rerank-l6-int8.onnx")),
        ];

        Console.WriteLine("====================================================================================");
        Console.WriteLine("SUITE 1: Codex's Exact Frozen 102-Case Benchmark (68 dev fit -> 34 held-out test)");
        Console.WriteLine("====================================================================================");
        Console.WriteLine("| Method | Disk MB | Cutoff / Margin | Exact | Rel | Close | None FP | Top-1 (20 pos) | Raw Top-3 (20 pos) | Avg Extra |");
        Console.WriteLine("| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        var fittedFilters = new Dictionary<string, LeadFilter>();
        foreach (var m in methods)
        {
            var coord = new RecordSearchCoordinator(queries, m.Retriever);
            var allTrials = cases.Select(c => new CaseTrial(c, coord.Find(c.Text))).ToArray();
            var filter = m.Retriever is null ? new LeadFilter(1f, 1f, 0f) : Calibrator.Fit(allTrials, m.AllowMarginPruning);
            fittedFilters[m.Name] = filter;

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
        Console.WriteLine("Held-out failure check on Codex's tricky negative cases (car factory dashboards, RabbitMQ, tax returns):");
        string[] trickyNegs = ["Building dashboards in a car factory", "RabbitMQ", "Preparing tax returns for tenants", "Conversational German"];
        foreach (var q in trickyNegs)
        {
            var miniOut = fittedFilters["Codex MiniLM FP32"].Select(new RecordSearchCoordinator(queries, denseMiniFp32).Find(q).Leads);
            var l6Out = fittedFilters["2-Stage MiniLM-INT8 + Rerank-L6"].Select(new RecordSearchCoordinator(queries, twoStageL6).Find(q).Leads);
            var l12Out = fittedFilters["2-Stage MiniLM-INT8 + Rerank-L12"].Select(new RecordSearchCoordinator(queries, twoStageL12).Find(q).Leads);
            Console.WriteLine($"  \"{q}\" -> MiniLM-FP32: [{FormatLeads(miniOut)}] | 2-Stage-L6: [{FormatLeads(l6Out)}] | 2-Stage-L12: [{FormatLeads(l12Out)}]");
        }

        Console.WriteLine();
        Console.WriteLine("====================================================================================");
        Console.WriteLine("SUITE 2: Codex's Exact 60 Chat Questions (phase2.psv) - Project Discovery & Precision");
        Console.WriteLine("====================================================================================");
        // Ground-truth expected project for the 10 project questions (Q21-Q30) and Q18 (feature flags) from phase2.psv.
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

        Console.WriteLine("| Method | Q21-30 Top-1 | Q21-30 In Leads | Q18 (Flags) | Avg Leads/Q (Q21-30) | Unsupported FP (Q51-60) | Total Leads (60Q) |");
        Console.WriteLine("| --- | ---: | ---: | --- | ---: | ---: | ---: |");

        foreach (var m in methods.Where(x => x.Retriever is not null))
        {
            var router = new DetailChatRouter(knowledge, m.Retriever, fittedFilters[m.Name]);
            int top1 = 0, inLeads = 0, q21Leads = 0, unsupFp = 0, totalLeads = 0;
            bool q18Hit = false;

            foreach (var row in phase2Rows)
            {
                var leads = router.GetLeads(row.Question);
                totalLeads += leads.Length;

                if (row.Id == "Q18")
                {
                    q18Hit = leads.Any(l => l.Kind == LeadKind.Project && l.Id == projectTruth["Q18"]);
                }

                if (row.Group == "project")
                {
                    q21Leads += leads.Length;
                    var expected = projectTruth[row.Id];
                    var projLeads = leads.Where(l => l.Kind == LeadKind.Project).ToArray();
                    if (projLeads.Length > 0 && projLeads[0].Id == expected)
                    {
                        top1++;
                    }

                    if (projLeads.Any(l => l.Id == expected))
                    {
                        inLeads++;
                    }
                }
                else if (row.Group == "unsupported" && leads.Length > 0)
                {
                    unsupFp++;
                }
            }

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"| {m.Name} | {top1}/10 | {inLeads}/10 | {(q18Hit ? "HIT" : "miss")} | {q21Leads / 10.0:F2} | {unsupFp}/10 | {totalLeads} |"));
        }

        Console.WriteLine();
        Console.WriteLine("====================================================================================");
        Console.WriteLine("SUITE 3: Scaled Fictional Portfolios (18 Projects vs 100 Projects - Buried Details)");
        Console.WriteLine("====================================================================================");

        foreach (var size in new[] { 18, 100 })
        {
            var (scaledKb, scaledCases) = ScaledPortfolio.Build(size);
            var scaledQueries = new RecordQueries(scaledKb);
            var scaledCodexPassages = ContextualChunker.BuildCodexPassages(scaledKb);
            var scaledCtxPassages = ContextualChunker.BuildContextualPassages(scaledKb);

            var sCodexWord = new CodexWordOverlapIndex(scaledCodexPassages);
            var sMiniFp32 = new DensePassageIndex(scaledCodexPassages, miniFp32, "Codex MiniLM FP32");
            var sBm25 = new Bm25Index(scaledCtxPassages, "Contextual BM25");
            var sMiniInt8 = new DensePassageIndex(scaledCtxPassages, miniInt8, "Contextual MiniLM INT8");
            var sHybrid = new ScoreHybridRetriever(scaledCtxPassages, sBm25, sMiniInt8, "Hybrid (BM25+MiniLM-INT8)");
            var sTwoL6 = new TwoStageRetriever(scaledCtxPassages, sHybrid, rerankL6, "2-Stage MiniLM-INT8 + Rerank-L6", rerankCandidates: 6, stage1Blend: 0.45f);
            var sTwoL12 = new TwoStageRetriever(scaledCtxPassages, sHybrid, rerankL12, "2-Stage MiniLM-INT8 + Rerank-L12", rerankCandidates: 6, stage1Blend: 0.45f);

            (string Name, IRecordRetriever Retriever, LeadFilter Filter)[] scaledMethods =
            [
                ("Codex Word Overlap", sCodexWord, fittedFilters["Codex Word Overlap"]),
                ("Codex MiniLM FP32", sMiniFp32, fittedFilters["Codex MiniLM FP32"]),
                ("Contextual BM25", sBm25, fittedFilters["Contextual BM25"]),
                ("Hybrid (BM25+MiniLM-INT8)", sHybrid, fittedFilters["Hybrid (BM25+MiniLM-INT8)"]),
                ("2-Stage MiniLM-INT8 + Rerank-L6", sTwoL6, fittedFilters["2-Stage MiniLM-INT8 + Rerank-L6"]),
                ("2-Stage MiniLM-INT8 + Rerank-L12", sTwoL12, fittedFilters["2-Stage MiniLM-INT8 + Rerank-L12"]),
            ];

            Console.WriteLine($"--- Portfolio Size: {size} Projects ({scaledCtxPassages.Length} contextual passages) ---");
            Console.WriteLine("| Method | Top-1 (16 buried) | In Leads (16 buried) | Avg Extra Leads | Negative FP (10) | Query p50 / p95 (ms) |");
            Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: |");

            var detailCases = scaledCases.Where(c => c.Kind == "buried-detail").ToArray();
            var negCases = scaledCases.Where(c => c.Kind == "unsupported").ToArray();

            foreach (var (name, retriever, filter) in scaledMethods)
            {
                // Warm up
                _ = retriever.Search(detailCases[0].Question, 3);

                var latencies = new List<double>();
                int top1 = 0, inLeads = 0, extra = 0, negFp = 0;

                foreach (var c in detailCases)
                {
                    var sw = Stopwatch.StartNew();
                    var raw = retriever.Search(c.Question, 3);
                    var selected = filter.Select(raw, 3);
                    sw.Stop();
                    latencies.Add(sw.Elapsed.TotalMilliseconds);

                    var projIds = selected.Where(l => l.Kind == LeadKind.Project).Select(l => l.Id).ToArray();
                    if (projIds.Length > 0 && projIds[0] == c.ExpectedProjectId)
                    {
                        top1++;
                    }

                    if (projIds.Contains(c.ExpectedProjectId, StringComparer.Ordinal))
                    {
                        inLeads++;
                    }

                    extra += selected.Count(l => l.Kind != LeadKind.Project || l.Id != c.ExpectedProjectId);
                }

                foreach (var c in negCases)
                {
                    var sw = Stopwatch.StartNew();
                    var selected = filter.Select(retriever.Search(c.Question, 3), 3);
                    sw.Stop();
                    latencies.Add(sw.Elapsed.TotalMilliseconds);
                    if (selected.Length > 0)
                    {
                        negFp++;
                    }
                }

                latencies.Sort();
                double p50 = Percentile(latencies, 0.50);
                double p95 = Percentile(latencies, 0.95);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {name} | {top1}/16 | {inLeads}/16 | {extra / 16.0:F2} | {negFp}/10 | {p50:F2} / {p95:F2} |"));
            }
        }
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
            case "codex-mini-fp32":
            {
                var enc = new OnnxBiEncoder(new("Codex MiniLM FP32", Art("mini-fp32.onnx"), Art("mini-fp32.vocab.txt"), PoolingMode.Mean, 128));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                retriever = new DensePassageIndex(ContextualChunker.BuildCodexPassages(knowledge), enc);
                swIndex.Stop();
                break;
            }
            case "codex-bge-fp32":
            {
                var enc = new OnnxBiEncoder(new("Codex BGE FP32", Art("bge-fp32.onnx"), Art("bge-fp32.vocab.txt"), PoolingMode.Cls, 512, "Represent this sentence for searching relevant passages: "));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                retriever = new DensePassageIndex(ContextualChunker.BuildCodexPassages(knowledge), enc);
                swIndex.Stop();
                break;
            }
            case "bm25":
            {
                swLoad.Stop();
                swIndex.Start();
                retriever = new Bm25Index(ContextualChunker.BuildContextualPassages(knowledge));
                swIndex.Stop();
                break;
            }
            case "hybrid-int8":
            {
                var enc = new OnnxBiEncoder(new("MiniLM INT8", Art("mini-int8.onnx"), Art("mini-int8.vocab.txt"), PoolingMode.Mean, 128));
                d1 = enc;
                swLoad.Stop();
                swIndex.Start();
                var passages = ContextualChunker.BuildContextualPassages(knowledge);
                retriever = new ScoreHybridRetriever(passages, new Bm25Index(passages), new DensePassageIndex(passages, enc), "Hybrid INT8");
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
                var passages = ContextualChunker.BuildContextualPassages(knowledge);
                var hybrid = new ScoreHybridRetriever(passages, new Bm25Index(passages), new DensePassageIndex(passages, enc), "Hybrid INT8");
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
                var passages = ContextualChunker.BuildContextualPassages(knowledge);
                var hybrid = new ScoreHybridRetriever(passages, new Bm25Index(passages), new DensePassageIndex(passages, enc), "Hybrid INT8");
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

            // Warm-up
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

    private static string FormatLeads(IReadOnlyList<RetrievalLead> leads) =>
        leads.Count == 0 ? "none" : string.Join(", ", leads.Select(l => $"{l.Id} ({l.Score:F2})"));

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
