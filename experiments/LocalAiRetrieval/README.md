# Local AI Retrieval Prototype

Reproducible .NET 10 / ONNX Runtime prototype and ablated benchmark suite for [`docs/local-ai-architecture.md`](../../docs/local-ai-architecture.md).

> **Draft experiment note:** `LocalAiRetrieval` and `LocalAiRetrieval.Tests` are intentionally outside `OnRecord.slnx` and GitHub Actions CI workflows while this PR remains a draft, so no ONNX dependencies or CI overhead enter `main` prematurely. `cases.psv` and `phase2.psv` are pinned copies of the fixtures in PR #137 and should be deduplicated into one shared location if both branches ever merge.

## What is included

- `Ports.cs` — Clean Architecture retrieval port (`IRecordRetriever`, `RetrievalLead`, `RecordPassage`) returning verified `(kind, id)` leads only.
- `ContextualChunker.cs` — `PassageBuilder` supporting both plain token-split passages and contextual passages using actual tokenizer token budgets (`<= 120` tokens).
- `Bm25Index.cs` — Technical-token-aware Okapi BM25 retriever (fixed plural stemming, hyphen splitting, dynamic `Profile.Name` handling) + the #137 binary word-overlap control.
- `OnnxBiEncoder.cs` — SIMD-accelerated (`TensorPrimitives`) INT8/FP32 ONNX bi-encoder with safe token windowing and resilient `TryLoad` fallback.
- `OnnxCrossEncoder.cs` — Batched INT8 ONNX cross-encoder reranker (`ms-marco-MiniLM-L-6-v2` / `L-12-v2`) with linear normalized logit scoring.
- `TwoStageRetriever.cs` — Score-weighted hybrid fusion (`BM25 + INT8 Bi-Encoder`), Stage-2 cross-encoder reranking, coordinator, and relative-margin `LeadFilter`.
- `DetailChatRouter.cs` — Verified ID-only lead builder with runtime search fallback and an optional static ID + title directory helper.
- `ScaledPortfolio.cs` — Deterministic fictional 18- and 100-project portfolios (Contoso, Fabrikam, Northwind) with 16 varied near-match distractor archetypes, 16 direct questions, 16 paraphrased questions, and 10 unsupported controls.
- `BenchmarkSuite.cs` — Runs Suites 1A/1B (flat vs. margin-pruned ablations), Suite 2 (`phase2.psv`), Suite 3 (18/100-project direct & paraphrased scaling), and Suite 4 (fresh-process CPU latency and peak RSS).
- `fetch-models.sh` — Downloads pinned Hugging Face commit revisions and checks SHA-256 checksums for every ONNX model and vocabulary file.

## Run

```bash
# 1. Download pinned INT8 and FP32 ONNX models into git-ignored artifacts/ (verifies SHA-256)
bash experiments/LocalAiRetrieval/fetch-models.sh

# 2. Run offline unit and AnswerVisitorQuestion integration tests (no model download required)
dotnet test experiments/LocalAiRetrieval.Tests/LocalAiRetrieval.Tests.csproj -c Release

# 3. Run Suites 1-3 (fair ablations across all methods)
dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release

# 4. Run fresh-process resource measurements (Suite 4)
for mode in bm25 mini-fp32 bge-fp32 mini-int8 hybrid-int8 two-stage-l6 two-stage-l12; do
  dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release --no-build -- resource "$mode"
done
```
