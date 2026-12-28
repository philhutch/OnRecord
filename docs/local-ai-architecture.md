# Local AI Retrieval Architecture for Detailed Chat Answers

A design proposal, working .NET 10 / ONNX Runtime prototype, and ablated benchmark comparing quantized INT8 bi-encoder, hybrid BM25 + dense, and two-stage cross-encoder retrieval against the FP32 semantic-search baselines in [#134](https://github.com/philhutch/OnRecord/issues/134) and [PR #137](https://github.com/philhutch/OnRecord/pull/137). Written with the made-up example person (`examples/jordan-sample/`) and fictional Contoso / Fabrikam / Northwind portfolios.

## Product problem

In OnRecord, `find_evidence` and `list_experience` return one-line project summaries (`ProjectSummary`), whereas the concrete mechanisms, constraints, and outcomes live inside each project's full Markdown `Story` (returned only by `get_project`). When a visitor asks about a specific detail buried inside a project story — such as staged feature-flag rollbacks, parameterised queries, or a Greek fallback font fix — the chatbot needs to open the right project immediately rather than stopping at a summary or missing the project on larger portfolios.

This proposal evaluates running local CPU-only ONNX retrieval inside .NET with:

- Zero external embedding APIs and zero vector database infrastructure (in-memory SIMD `TensorPrimitives` cosine search).
- `RecordQueries` untouched and 100% deterministic.
- Full compliance with `EvidenceCheck` + `RecordWording` ([#140](https://github.com/philhutch/OnRecord/pull/140)): only verified `(kind, id)` leads leave the retriever — never author headings or raw body excerpts.
- Graceful degradation when model files are missing, corrupted, or fail at query time.

## Architecture overview

```mermaid
flowchart TD
    Q["Visitor Question"] --> P["Policy & Small-Talk Gate\n(RecordQueries — deterministic)"]
    P -- "Small talk / FAQ / Declined" --> E["Standard Chat Flow\n(no retrieval leads)"]
    P -- "Experience / Detail Question" --> S1A["Stage 1A: Technical-Token BM25\n(plain token-split passages)"]
    P -- "Experience / Detail Question" --> S1B["Stage 1B: INT8 ONNX Bi-Encoder\n(all-MiniLM-L6-v2, 22 MB)"]
    S1A --> F["Score-Weighted Hybrid Fusion\n(dense + bounded BM25)"]
    S1B --> F
    F --> S2["Optional Stage 2: Batched INT8 Cross-Encoder\n(ms-marco-MiniLM-L-6-v2, 23 MB, top-6 sources)"]
    S2 --> M["Calibrated Cutoff + Relative Margin Pruning\n(drops weak trailing leads)"]
    M --> R["DetailChatRouter\n(verified kind + id only — no headings or excerpts)"]
    R --> C["AnswerVisitorQuestion\n• Optional static ID + title directory (open decision from #113)\n• Post-cache lead block (requires IChatModel cache-breakpoint change)\n• EvidenceCheck & AnswerSources enforce get_project lookup"]
```

### Design choices and what the ablations showed

| Component | Baseline (#137) | Prototype (`experiments/LocalAiRetrieval`) | Ablation outcome |
| --- | --- | --- | --- |
| **Passage splitting** | Plain paragraphs/bullets; throws over 128 tokens | **Plain passages with tokenizer-based sliding-window splitting** (`<= 120` tokens) | Plain passages **outperformed** verbose contextual prefixes (`Project: Title (Role; skills...)`) on every neural model (repeating metadata drowned out short bullets inside 128 tokens). Both variants are kept in the benchmark table below. |
| **Model precision** | FP32 (`all-MiniLM-L6-v2` 86 MB, `bge-small-en-v1.5` 127 MB) | **INT8 quantized ONNX** (`mini-int8` 22 MB alone, or `mini-int8` + `rerank-l6-int8` = **44 MB** combined) | 50–75% smaller on disk, **43% less peak RAM** (`109–114 MiB` vs. `198 MiB` for MiniLM FP32), and ~1.6× faster on CPU. |
| **Margin pruning** | Flat cutoff returning up to 3 leads | **Relative margin pruning** (`score >= max(show, top * margin)`) | **Helps every method**, including the FP32 baselines. Reported both with and without pruning for all methods below so pruning gains are not conflated with model gains. |
| **Lead payload** | Source kind + ID | **Verified `(kind, id)` only** (no author Markdown headings or excerpts) | Prevents factual headings from leaking past `EvidenceCheck`. |
| **Prompt caching & directory** | Single system prompt (`ExtraInstructions`) | **Requires an `IChatModel` change** to place per-question leads after an explicit cache breakpoint | Today `ChatOptions.ExtraInstructions` sits inside the single system prompt, so putting per-question leads there busts system-prompt caching. A static ID + title directory is kept **optional** because #113 excluded a static index from the default prompt. |
| **Error handling** | Load errors partially caught | `TryLoad` catches missing/damaged models & vocabs (`ArgumentException`, `InvalidDataException`, `IOException`, `OnnxRuntimeException`, `DllNotFoundException`); `DetailChatRouter.GetLeads` catches runtime search errors | A missing model, damaged vocab file, or query-time exception falls back to ordinary tool-only chat without failing the visitor's question. |

### Clean Architecture & production placement

If adopted beyond `experiments/LocalAiRetrieval`:

- **`OnRecord.Domain`:** No changes.
- **`OnRecord.Application`:** Defines `IRecordRetriever` / `RetrievalLead` (`Ports.cs`) and keeps `RecordQueries` 100% deterministic. Integrating per-question leads without cache invalidation requires extending `IChatModel` / `ChatRequest` to support a separate post-cache instruction block after the cached static prompt.
- **`OnRecord.Infrastructure.LocalAi` (optional project):** Isolates `PassageBuilder`, `Bm25Index`, `OnnxBiEncoder`, `OnnxCrossEncoder`, and `TwoStageRetriever` so deployments without local retrieval pay zero ONNX dependency or container image cost.
- **Local generative SLM note (workstation / offline):** `OnRecord.Infrastructure` already supports `Microsoft.Extensions.AI` (`IChatClient` via `ChatClientChatModel`), allowing local Ollama or ONNX Runtime GenAI models during offline development. On small scale-to-zero CPU cloud containers, local ONNX retrieval (4–44 ms, 109–164 MiB RSS) is far more practical than CPU-only LLM generation.

---

## Ablated head-to-head benchmarks

### Methodology & fixed hyperparameters

- **Calibration:** `Calibrator.Fit` fits `(Show, Related, MarginRatio)` strictly on the 68 `dev` rows of the published `cases.psv` set (copied from #137), using the ≤20% negative false-positive ceiling on `none` cases. Because `cases.psv` and `phase2.psv` were already published in #137, treat Suites 1–2 as a **published comparison benchmark**, not a blind holdout; a fresh, unseen question set should be frozen before any production rollout.
- **Hand-chosen (unfitted) settings:** `bm25Weight = 0.20` with `tanh(bm25 / 5)` (chosen to bound BM25 cleanly into `[0, 1)` while letting dense cosine dominate semantic ranking), `rerankCandidates = 6` distinct sources (keeps Stage-2 work bounded and $O(K)$ on large portfolios), and `stage1Blend = 0.45` (simple ~half-and-half blend of Stage-1 score and linearly normalized MS MARCO logits `(logit + 12) / 24`).
- **Equal pruning:** Every method is evaluated under **both** flat cutoffs (`Margin = 0.00`) and equal dev-fitted margin pruning so baseline and new methods are compared apples-to-apples.

### Suite 1A — Published 34 test cases (`cases.psv`), flat cutoff (NO margin pruning)

| Method | Disk (MB) | Cutoff | Exact | Rel | Close | None FP ↓ | Top-1 (20 pos) | Raw Top-3 | Avg Extra ↓ |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Direct (`RecordQueries`) | 0 | 1.00 | 4/4 | 0/10 | 0/10 | 0/10 | 0/20 | 0/20 | 0.00 |
| Word Overlap (plain) | 0 | 0.18 | 4/4 | 7/10 | 2/10 | 3/10 | 7/20 | 15/20 | 0.38 |
| BM25 (plain) | 0 | 2.00 | 4/4 | 9/10 | 4/10 | 4/10 | 12/20 | 14/20 | 0.41 |
| BM25 (contextual) | 0 | 1.94 | 4/4 | 9/10 | 4/10 | 3/10 | 12/20 | 15/20 | 0.32 |
| MiniLM FP32 (plain, #137 baseline) | 86 | 0.32 | 4/4 | 7/10 | 4/10 | 3/10 | 11/20 | 18/20 | 0.35 |
| MiniLM FP32 (contextual) | 86 | 0.33 | 4/4 | 5/10 | 2/10 | 2/10 | 7/20 | 18/20 | 0.29 |
| BGE FP32 (plain, #137 baseline) | 127 | 0.62 | 4/4 | 7/10 | 4/10 | 3/10 | 11/20 | 15/20 | 0.62 |
| MiniLM INT8 (plain) | 22 | 0.33 | 4/4 | 6/10 | 3/10 | 1/10 | 9/20 | 18/20 | 0.26 |
| MiniLM INT8 (contextual) | 22 | 0.31 | 4/4 | 5/10 | 5/10 | 3/10 | 9/20 | 17/20 | 0.41 |
| Hybrid INT8 (plain) | 22 | 0.29 | 4/4 | 7/10 | 5/10 | 4/10 | 12/20 | 18/20 | 0.38 |
| Hybrid INT8 (contextual) | 22 | 0.29 | 4/4 | 8/10 | 4/10 | 3/10 | 11/20 | 17/20 | 0.26 |
| 2-Stage Rerank-L6 Pure (plain) | 44 | 0.08 | 4/4 | 8/10 | 3/10 | 1/10 | 10/20 | 16/20 | 0.44 |
| **2-Stage MiniLM-INT8 + L6 (plain)** | **44** | 0.18 | **4/4** | **9/10** | **5/10** | **2/10** | **14/20** | **18/20** | 0.41 |
| 2-Stage MiniLM-INT8 + L6 (contextual) | 44 | 0.18 | 4/4 | 8/10 | 5/10 | 2/10 | 12/20 | 17/20 | 0.35 |
| 2-Stage MiniLM-INT8 + L12 (plain) | 55 | 0.17 | 4/4 | 9/10 | 5/10 | 3/10 | 13/20 | 18/20 | 0.56 |
| 2-Stage BGE-INT8 + L6 (plain) | 55 | 0.28 | 4/4 | 9/10 | 4/10 | 2/10 | 13/20 | 17/20 | 0.41 |

### Suite 1B — Same 34 test cases, ALL methods WITH equal margin pruning

| Method | Disk (MB) | Cutoff / Margin | Exact | Rel | Close | None FP ↓ | Top-1 (20 pos) | Avg Extra ↓ |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Word Overlap (plain) | 0 | 0.18 / 0.75 | 4/4 | 7/10 | 2/10 | 3/10 | 7/20 | 0.32 |
| BM25 (plain) | 0 | 2.00 / 0.75 | 4/4 | 8/10 | 4/10 | 4/10 | 12/20 | 0.32 |
| BM25 (contextual) | 0 | 1.94 / 0.75 | 4/4 | 9/10 | 4/10 | 3/10 | 12/20 | 0.26 |
| MiniLM FP32 (plain) | 86 | 0.32 / 0.75 | 4/4 | 7/10 | 4/10 | 3/10 | 11/20 | 0.32 |
| MiniLM INT8 (plain) | 22 | 0.33 / 0.75 | 4/4 | 6/10 | 3/10 | 1/10 | 9/20 | 0.21 |
| Hybrid INT8 (plain) | 22 | 0.29 / 0.65 | 4/4 | 7/10 | 5/10 | 4/10 | 12/20 | 0.35 |
| Hybrid INT8 (contextual) | 22 | 0.29 / 0.75 | 4/4 | 8/10 | 4/10 | 3/10 | 11/20 | 0.24 |
| 2-Stage Rerank-L6 Pure (plain) | 44 | 0.08 / 0.35 | 4/4 | 8/10 | 3/10 | 1/10 | 10/20 | 0.38 |
| **2-Stage MiniLM-INT8 + L6 (plain)** | **44** | 0.18 / 0.75 | **4/4** | **9/10** | **5/10** | **2/10** | **14/20** | **0.29** |
| 2-Stage MiniLM-INT8 + L6 (contextual) | 44 | 0.18 / 0.75 | 4/4 | 8/10 | 5/10 | 2/10 | 12/20 | 0.26 |
| 2-Stage MiniLM-INT8 + L12 (plain) | 55 | 0.17 / 0.75 | 4/4 | 9/10 | 5/10 | 3/10 | 13/20 | 0.41 |
| 2-Stage BGE-INT8 + L6 (plain) | 55 | 0.28 / 0.65 | 4/4 | 9/10 | 4/10 | 2/10 | 13/20 | 0.38 |

Note on small sample sizes: each group has 10 rows, so `7/10 → 9/10` is two questions. None of these local methods solves proprietary product-to-concept matching for visitor-facing job-match labels (`Close` peaks at `5/10`), so similarity scores should stay out of visitor-facing claims in #33.

### Suite 2 — Published 60 chat questions (`phase2.psv`)

| Method | Flat `Q21–30` Top-1 / In | Pruned `Q21–30` Top-1 / In | `Q18` (Flags) | Flat / Pruned Leads/Q ↓ | Pruned Unsup FP (`Q51–60`) ↓ |
| --- | --- | --- | --- | --- | ---: |
| Word Overlap (plain) | 4/10 · 4/10 | 4/10 · 4/10 | miss | 1.00 / 0.80 | 2/10 |
| BM25 (plain) | 9/10 · 9/10 | 9/10 · 9/10 | miss | 1.80 / 1.20 | 3/10 |
| MiniLM FP32 (plain) | 8/10 · 9/10 | 8/10 · 9/10 | miss | 1.30 / 1.20 | 2/10 |
| MiniLM FP32 (contextual) | 4/10 · 5/10 | 4/10 · 5/10 | miss | 0.80 / 0.80 | 1/10 |
| BGE FP32 (plain) | 7/10 · 8/10 | 7/10 · 8/10 | miss | 1.00 / 1.00 | 0/10 |
| **MiniLM INT8 (plain)** | **9/10 · 9/10** | **9/10 · 9/10** | miss | 1.20 / 1.20 | **1/10** |
| MiniLM INT8 (contextual) | 6/10 · 7/10 | 6/10 · 7/10 | miss | 1.00 / 1.00 | 1/10 |
| **Hybrid INT8 (plain)** | **9/10 · 9/10** | **9/10 · 9/10** | miss | 1.40 / 1.20 | **1/10** |
| 2-Stage Rerank-L6 Pure (plain) | 7/10 · 9/10 | 7/10 · 9/10 | **HIT** | 1.40 / 1.40 | 8/10 |
| **2-Stage MiniLM-INT8 + L6 (plain)** | **9/10 · 10/10** | **9/10 · 10/10** | miss | 1.40 / 1.20 | 3/10 |
| 2-Stage MiniLM-INT8 + L12 (plain) | 9/10 · 10/10 | 9/10 · 10/10 | miss | 1.50 / 1.20 | 5/10 |
| 2-Stage BGE-INT8 + L6 (plain) | 9/10 · 10/10 | 9/10 · 10/10 | miss | 1.50 / 1.50 | 3/10 |

### Suite 3 — Scaled fictional portfolios (18 & 100 projects, 16 varied distractor archetypes, direct + paraphrased questions)

All methods use identical plain token-split passages and equal dev-fitted cutoffs/margins:

| Portfolio | Method | Direct Top-1 / In (/16) | Paraphrased Top-1 / In (/16) | Extra Flat / Pruned ↓ | Neg FP Flat / Pruned (/10) ↓ | Query p50 / p95 (ms) |
| --- | --- | --- | --- | --- | --- | ---: |
| **18 projects** | Word Overlap (plain) | 13/16 · 13/16 | 4/16 · 4/16 | 0.03 / 0.03 | 0/10 / 0/10 | 0.09 / 0.13 |
| **18 projects** | BM25 (plain) | 16/16 · 16/16 | 11/16 · 13/16 | 2.06 / 0.59 | 4/10 / 4/10 | 0.03 / 0.05 |
| **18 projects** | MiniLM FP32 (plain) | 16/16 · 16/16 | **15/16 · 16/16** | 0.59 / 0.31 | 1/10 / 1/10 | 11.31 / 14.76 |
| **18 projects** | **MiniLM INT8 (plain)** | **16/16 · 16/16** | **15/16 · 16/16** | 0.62 / 0.38 | 1/10 / 1/10 | **7.15 / 10.37** |
| **18 projects** | Hybrid INT8 (plain) | 16/16 · 16/16 | 13/16 · 16/16 | 1.25 / 0.59 | 1/10 / 1/10 | 7.24 / 9.60 |
| **18 projects** | 2-Stage MiniLM-INT8 + L6 (plain) | 16/16 · 16/16 | 12/16 · 13/16 | 0.72 / **0.19** | **0/10 / 0/10** | 73.26 / 93.39 |
| **18 projects** | 2-Stage MiniLM-INT8 + L12 (plain) | 16/16 · 16/16 | 14/16 · 15/16 | 1.00 / 0.28 | 1/10 / 1/10 | 133.87 / 163.05 |
| **100 projects** | Word Overlap (plain) | 13/16 · 13/16 | 4/16 · 4/16 | 0.09 / 0.06 | 0/10 / 0/10 | 0.53 / 0.69 |
| **100 projects** | BM25 (plain) | 16/16 · 16/16 | 8/16 · 11/16 | 2.16 / 0.81 | 5/10 / 5/10 | 0.10 / 0.17 |
| **100 projects** | MiniLM FP32 (plain) | 16/16 · 16/16 | **13/16 · 15/16** | 1.19 / 0.69 | 1/10 / 1/10 | 11.32 / 15.58 |
| **100 projects** | **MiniLM INT8 (plain)** | **16/16 · 16/16** | **13/16 · 15/16** | 1.12 / 0.72 | 1/10 / 1/10 | **7.33 / 9.24** |
| **100 projects** | Hybrid INT8 (plain) | 16/16 · 16/16 | 12/16 · 13/16 | 1.75 / 0.97 | 1/10 / 1/10 | 7.56 / 9.80 |
| **100 projects** | 2-Stage MiniLM-INT8 + L6 (plain) | 16/16 · 16/16 | 10/16 · 11/16 | 1.25 / 0.56 | **0/10 / 0/10** | 65.31 / 84.56 |
| **100 projects** | 2-Stage MiniLM-INT8 + L12 (plain) | 16/16 · 16/16 | 11/16 · 12/16 | 1.53 / **0.53** | **0/10 / 0/10** | 119.42 / 146.04 |

What the paraphrased scaled suite reveals:
- **Lexical vs. semantic gap is real on paraphrased buried details:** BM25 dropped from `16/16` (direct) to `11/16` (18 projects) and `8/16` Top-1 (100 projects) with `4–5/10` negative FP, while `MiniLM INT8 (plain)` held `15/16` Top-1 (`16/16` in leads) at 18 projects and `13/16` Top-1 (`15/16` in leads) at 100 projects with `1/10` negative FP.
- **`MiniLM INT8 (plain)` matched 86 MB `MiniLM FP32 (plain)` identically on both 18- and 100-project paraphrased recall**, at **1/4 the disk size** and **~45% less RAM**.
- **Cross-encoder trade-off:** `2-Stage MiniLM-INT8 + L6 (plain)` had the strongest `cases.psv` Top-1 (`14/20`), `phase2` project recall (`10/10`), and negative rejection (`0/10` on both 18 and 100 projects, lowest pruned extra leads at `0.19` / `0.56`), **but** lost recall on heavily paraphrased 100-project questions (`10/16` vs. `13/16`) because MS MARCO cross-encoders penalize pairs with very few shared literal terms.

### Suite 4 — Fresh-process CPU resources (`examples/jordan-sample/`, plain token-split passages)

| Method | Disk (MB) | Load + Index (ms) | 1-Q p50 / p95 (ms) | 9-line p50 / p95 (ms) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| BM25 (plain) | 0 | 0 + 23 | 0.02 / 0.09 | 0.22 / 0.62 | 32 |
| MiniLM FP32 (plain) | 86 | 448 + 421 | 7.13 / 8.07 | 65.58 / 73.92 | 198 |
| BGE FP32 (plain) | 127 | 664 + 692 | 21.11 / 21.99 | 194.83 / 204.36 | 279 |
| **MiniLM INT8 (plain)** | **22** | **302 + 308** | **4.41 / 4.93** | **38.86 / 60.32** | **109** |
| **Hybrid INT8 (plain)** | **22** | **287 + 332** | **4.67 / 6.12** | **41.07 / 53.55** | **114** |
| **2-Stage MiniLM-INT8 + L6 (plain)** | **44** | **400 + 330** | **43.75 / 50.34** | 523.15 / 596.27 | **164** |
| 2-Stage MiniLM-INT8 + L12 (plain) | 55 | 484 + 334 | 83.88 / 103.86 | 1011.39 / 1046.99 | 180 |

## Takeaway & next step

1. **Use plain token-split passages, not contextual prefixes** — contextual prefixes degraded every neural model.
2. **Use INT8 quantization + margin pruning** — `MiniLM INT8 (plain)` with margin pruning delivers virtually identical recall to the 86 MB FP32 baseline on paraphrased 18- and 100-project portfolios (`15/16` and `13/16` Top-1) at **22 MB disk, 109 MiB peak RSS, and 4.4 ms p50**.
3. **Cross-encoder reranking (`2-Stage MiniLM-INT8 + L6 (plain)`, 44 MB, 164 MiB RSS, 44 ms p50)** improves `cases.psv` Top-1 (`14/20`), `phase2` project recall (`10/10`), and negative rejection (`0/10`), at the cost of lower recall on heavily paraphrased 100-project queries (`10/16` vs. `13/16`).
4. **Required before shipping:** None of the offline numbers here measure end-to-end chat answer detail. The next step is a live chat comparison (on fresh unseen questions, with an `IChatModel` post-cache block and without assuming a static title directory) comparing `BM25 (plain)`, `MiniLM INT8 (plain)`, and `2-Stage MiniLM-INT8 + L6 (plain)` on top of #140's `EvidenceCheck`.

## Reproduce locally

```bash
bash experiments/LocalAiRetrieval/fetch-models.sh
dotnet test experiments/LocalAiRetrieval.Tests/LocalAiRetrieval.Tests.csproj -c Release
dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release
```
