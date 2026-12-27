using OnRecord.Application.Queries;

namespace OnRecord.LocalAi;

/// <summary>
/// Stage-1 Score-Weighted Hybrid Recall (Contextual Okapi BM25 + INT8 ONNX Bi-Encoder).
/// Unlike rank-only RRF, preserving dense cosine magnitude ensures unrelated queries stay near 0 instead of
/// receiving high artificial rank scores.
/// </summary>
internal sealed class ScoreHybridRetriever : IRecordRetriever
{
    private readonly RecordPassage[] _passages;
    private readonly Bm25Index _bm25;
    private readonly DensePassageIndex _dense;
    private readonly float _bm25Weight;

    public string Name { get; }

    public ScoreHybridRetriever(
        RecordPassage[] passages,
        Bm25Index bm25,
        DensePassageIndex dense,
        string name,
        float bm25Weight = 0.20f)
    {
        _passages = passages;
        _bm25 = bm25;
        _dense = dense;
        Name = name;
        _bm25Weight = bm25Weight;
    }

    public IReadOnlyList<(int PassageIndex, float Score, float DenseScore)> SearchPassages(string query, int limit)
    {
        if (string.IsNullOrWhiteSpace(query) || _passages.Length == 0 || limit <= 0)
        {
            return [];
        }

        var bm25Map = _bm25.SearchPassages(query, 24).ToDictionary(x => x.PassageIndex, x => x.Score);
        var denseHits = _dense.SearchPassages(query, 24);
        var denseMap = denseHits.ToDictionary(x => x.PassageIndex, x => x.Score);

        var union = bm25Map.Keys.Union(denseMap.Keys);
        var scored = new List<(int Index, float Score, float DenseScore)>();
        foreach (var idx in union)
        {
            float dense = denseMap.GetValueOrDefault(idx);
            float bm25 = bm25Map.GetValueOrDefault(idx);
            // Smoothly bound BM25 into [0, 1) via tanh(bm25 / 5), preserving zero when no lexical match exists.
            float bm25Norm = bm25 > 0 ? MathF.Tanh(bm25 / 5f) : 0f;
            float combined = ((1f - _bm25Weight) * dense) + (_bm25Weight * bm25Norm);
            scored.Add((idx, combined, dense));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => _passages[x.Index].Id, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();
    }

    public IReadOnlyList<RetrievalLead> Search(string query, int limit) =>
        SearchPassages(query, _passages.Length)
            .Select(x => new RetrievalLead(_passages[x.PassageIndex].Kind, _passages[x.PassageIndex].Id, x.Score, _passages[x.PassageIndex].SectionHint))
            .DistinctBy(h => (h.Kind, h.Id))
            .Take(limit)
            .ToArray();
}

/// <summary>
/// Stage-1 Score-Weighted Hybrid Recall (BM25 + INT8 Bi-Encoder) -> Stage-2 Batched ONNX Cross-Encoder Reranker.
/// Supports pure cross-encoder scoring (<c>stage1Blend = 0</c>) or blended bi-encoder + cross-encoder scoring
/// so paraphrase smoothness and cross-token precision reinforce each other.
/// </summary>
internal sealed class TwoStageRetriever : IRecordRetriever
{
    private readonly RecordPassage[] _passages;
    private readonly ScoreHybridRetriever _stage1;
    private readonly OnnxCrossEncoder _reranker;
    private readonly int _rerankCandidates;
    private readonly float _stage1Blend;

    public string Name { get; }

    public TwoStageRetriever(
        RecordPassage[] passages,
        ScoreHybridRetriever stage1,
        OnnxCrossEncoder reranker,
        string name,
        int rerankCandidates = 6,
        float stage1Blend = 0.45f)
    {
        _passages = passages;
        _stage1 = stage1;
        _reranker = reranker;
        Name = name;
        _rerankCandidates = rerankCandidates;
        _stage1Blend = stage1Blend;
    }

    public IReadOnlyList<RetrievalLead> Search(string query, int limit)
    {
        if (string.IsNullOrWhiteSpace(query) || _passages.Length == 0 || limit <= 0)
        {
            return [];
        }

        var stage1Hits = _stage1.SearchPassages(query, 24);

        // Keep at most 1 best passage per distinct (Kind, Id) entering Stage 2 so top-K covers K distinct sources
        // while keeping Stage-2 CPU latency small and O(K) even on 100-project portfolios.
        var candidates = new List<(int Index, float Stage1Score)>(_rerankCandidates);
        var seenSources = new HashSet<(LeadKind, string)>();
        foreach (var hit in stage1Hits)
        {
            var key = (_passages[hit.PassageIndex].Kind, _passages[hit.PassageIndex].Id);
            if (!seenSources.Add(key))
            {
                continue;
            }

            candidates.Add((hit.PassageIndex, hit.Score));
            if (candidates.Count >= _rerankCandidates)
            {
                break;
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        var texts = candidates.Select(c => _passages[c.Index].Text).ToArray();
        var rerankScores = _reranker.ScoreBatchNormalized(query, texts);

        return candidates
            .Select((c, i) =>
            {
                float blended = ((1f - _stage1Blend) * rerankScores[i]) + (_stage1Blend * c.Stage1Score);
                return new RetrievalLead(
                    _passages[c.Index].Kind,
                    _passages[c.Index].Id,
                    blended,
                    _passages[c.Index].SectionHint);
            })
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Id, StringComparer.Ordinal)
            .DistinctBy(h => (h.Kind, h.Id))
            .Take(limit)
            .ToArray();
    }
}

/// <summary>
/// Combines authoritative deterministic <see cref="RecordQueries"/> matching with optional local AI leads,
/// never modifying direct results or upgrading evidence status.
/// </summary>
internal sealed class RecordSearchCoordinator(RecordQueries queries, IRecordRetriever? retriever)
{
    public CombinedRetrieval Find(string query, int maxLeads = 3)
    {
        var direct = queries.MatchRequirements([query]).Requirements.Single();
        if (retriever is null)
        {
            return new(direct, []);
        }

        var directSkillNames = direct.Skills.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var leads = retriever.Search(query, directSkillNames.Count + maxLeads)
            .Where(h => h.Kind != LeadKind.Skill || !directSkillNames.Contains(h.Id))
            .Take(maxLeads)
            .ToArray();

        return new(direct, leads);
    }
}

/// <summary>
/// Calibrated cutoff + relative margin pruning.
/// Secondary leads (#2, #3) are kept only when they pass <see cref="Show"/> AND stay within
/// <see cref="MarginRatio"/> of the top score, eliminating trailing noise while keeping genuine multi-project hits.
/// </summary>
internal sealed record LeadFilter(float Show, float Related, float MarginRatio = 0.0f)
{
    public RetrievalLead[] Select(IReadOnlyList<RetrievalLead> leads, int maxCount = 3)
    {
        if (leads.Count == 0 || leads[0].Score < Show)
        {
            return [];
        }

        float floor = MathF.Max(Show, leads[0].Score * MarginRatio);
        var selected = new List<RetrievalLead>(maxCount) { leads[0] };
        for (var i = 1; i < leads.Count && selected.Count < maxCount; i++)
        {
            if (leads[i].Score >= floor)
            {
                selected.Add(leads[i]);
            }
        }

        return [.. selected];
    }
}
