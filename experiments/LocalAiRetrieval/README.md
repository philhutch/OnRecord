# Local AI Retrieval Prototype

Reproducible .NET 10 / ONNX Runtime prototype and benchmark suite for [`docs/local-ai-architecture.md`](../../docs/local-ai-architecture.md).

## What is included

- `Ports.cs` — Clean Architecture retrieval port (`IRecordRetriever`, `RetrievalLead`, `RecordPassage`).
- `ContextualChunker.cs` — Context-enriched, section-aware, sliding-window passage chunker.
- `Bm25Index.cs` — Technical-token-aware Okapi BM25 retriever + Codex's binary word-overlap control.
- `OnnxBiEncoder.cs` — SIMD-accelerated (`TensorPrimitives`) INT8/FP32 ONNX bi-encoder with safe token windowing.
- `OnnxCrossEncoder.cs` — Batched INT8 ONNX cross-encoder reranker (`ms-marco-MiniLM-L-6-v2` / `L-12-v2`) with linear logit normalization.
- `TwoStageRetriever.cs` — Score-weighted hybrid fusion (`BM25 + INT8 Bi-Encoder`), Stage-2 cross-encoder reranking, coordinator, and relative-margin `LeadFilter`.
- `DetailChatRouter.cs` — Cached ID/title project directory + post-cache verified ID/section lead block integrated with `AnswerVisitorQuestion` and `#140`'s `EvidenceCheck`.
- `ScaledPortfolio.cs` — Deterministic fictional 18- and 100-project portfolios (Contoso, Fabrikam, Northwind) with 16 buried-body-detail questions and 10 unsupported controls.
- `BenchmarkSuite.cs` — Runs Suites 1–3 (accuracy & scaling) and Suite 4 (fresh-process CPU latency and peak RSS).

## Run

```bash
# 1. Download INT8 and FP32 ONNX models into git-ignored artifacts/
bash experiments/LocalAiRetrieval/fetch-models.sh

# 2. Run offline unit and AnswerVisitorQuestion integration tests (no model download required)
dotnet test experiments/LocalAiRetrieval.Tests/LocalAiRetrieval.Tests.csproj -c Release

# 3. Run Suites 1-3 (Codex's 102 cases, Codex's 60 chat questions, and 18/100-project scaling)
dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release

# 4. Run fresh-process resource measurements (Suite 4)
for mode in bm25 codex-mini-fp32 codex-bge-fp32 hybrid-int8 two-stage-l6 two-stage-l12; do
  dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release --no-build -- resource "$mode"
done
```
