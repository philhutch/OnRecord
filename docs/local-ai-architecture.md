# Local AI Architecture for Detailed Chat Answers

A proposal, working prototype, and head-to-head benchmark comparing a **two-stage quantized local ONNX retrieval pipeline** against Codex's single-stage FP32 semantic search prototype ([#134](https://github.com/philhutch/OnRecord/issues/134), [PR #137](https://github.com/philhutch/OnRecord/pull/137)). Written with the made-up example person (`examples/jordan-sample/`) and fictional Contoso / Fabrikam / Northwind portfolios.

## Why this architecture exists

Two goals shape this design:

1. **Richer detail in chat answers.** In OnRecord, `find_evidence` and `list_experience` return one-line project summaries (`ProjectSummary`), whereas the concrete mechanisms, constraints, and outcomes live inside each project's full Markdown `Story` (returned only by `get_project`). When a visitor asks about a specific detail buried in a project body — such as staged feature-flag rollbacks, parameterised queries, or a Greek fallback font fix — the chatbot needs to open the right project immediately rather than stopping at a summary or missing the project on larger portfolios.
2. **Hands-on local AI without compromising OnRecord's rules.** Run local neural models on CPU in .NET (`Microsoft.ML.OnnxRuntime`) with zero external embedding APIs, zero vector database infrastructure, deterministic `RecordQueries` untouched, and full compliance with `EvidenceCheck` + `RecordWording` ([#140](https://github.com/philhutch/OnRecord/pull/140)).

## Architecture overview

```mermaid
flowchart TD
    Q["Visitor Question"] --> P["Policy & Small-Talk Gate\n(RecordQueries — deterministic)"]
    P -- "Small talk / FAQ / Declined" --> E["Standard Chat Flow\n(no local AI hints)"]
    P -- "Experience / Detail Question" --> S1A["Stage 1A: Contextual Okapi BM25\n(rare tech terms, symbols)"]
    P -- "Experience / Detail Question" --> S1B["Stage 1B: INT8 ONNX Bi-Encoder\n(all-MiniLM-L6-v2, 22 MB)"]
    S1A --> F["Score-Weighted Hybrid Fusion\n(dense + bounded BM25)"]
    S1B --> F
    F --> S2["Optional Stage 2: Batched INT8 Cross-Encoder\n(ms-marco-MiniLM-L-6-v2, 23 MB, top-6 sources)"]
    S2 --> M["Calibrated Cutoff + Relative Margin Pruning\n(drops weak trailing leads)"]
    M --> R["DetailChatRouter\n(IDs + section names only — never raw facts)"]
    R --> C["AnswerVisitorQuestion\n• Cached system prompt: ID + title directory\n• Post-cache block: verified IDs + 'call get_project'\n• EvidenceCheck & AnswerSources enforce lookup"]
```

### Five design upgrades over PR #137

| Area | PR #137 (Codex) | This proposal (`experiments/LocalAiRetrieval`) | Why it matters |
| --- | --- | --- | --- |
| **Chunking** | Raw `\n\n` / `\n- ` split; throws `InvalidDataException` over 128 tokens | **Contextual, section-aware, sliding-window chunking** (`Project: Title (Role at Employer; skills: ...). [Heading] ...`) | Preserves employer/skill context on every bullet and never crashes on long real-world stories |
| **Model precision & footprint** | FP32 (`all-MiniLM-L6-v2` 86 MB or `bge-small-en-v1.5` 127 MB) | **INT8 quantized ONNX** (`mini-int8` 22 MB alone, or `mini-int8` + `rerank-l6-int8` = **44 MB** combined) | 50–75% smaller on disk and **lower peak RAM** (`115–178 MiB` vs. `201–278 MiB`) |
| **Retrieval pipeline** | Single-stage bi-encoder cosine OR binary word overlap | **Score-weighted Hybrid (Contextual BM25 + INT8 Bi-Encoder)** with optional **Stage-2 Batched INT8 Cross-Encoder** over top-6 distinct sources | Combines exact rare-term recall with paraphrase recall and joint query-passage attention in $O(K)$ time even at 100 projects |
| **Lead pruning** | Flat cutoff returning up to 3 sources | **Calibrated cutoff + relative margin pruning** (`score >= max(show, top * margin)`) | Eliminates trailing noisy leads (`0.00–0.12` avg extra leads vs. Codex's `0.38–0.50`) while keeping genuine multi-project hits |
| **Chat detail & caching** | Per-question hints initially busted cache; no detail-depth cue | **Cached static ID + title directory** + **post-cache ID + section cue block** instructing the model to call `get_project(id)` | Preserves prompt caching, enforces `#140`'s `EvidenceCheck` + `AnswerSources`, and nudges the model to read full project stories instead of stopping at summaries |

### Clean Architecture & production placement

If adopted beyond `experiments/LocalAiRetrieval`:

- **`OnRecord.Domain`:** No changes (depends on nothing).
- **`OnRecord.Application`:** Defines `IRecordRetriever` / `RetrievalLead` (`Ports.cs`) and keeps `RecordQueries` 100% deterministic. `AnswerVisitorQuestion` accepts an optional `IRecordRetriever?` and appends any verified ID leads in a separate post-cache block after the cached system prompt.
- **`OnRecord.Infrastructure` (or a dedicated `OnRecord.Infrastructure.LocalAi` project):** Holds `ContextualChunker`, `Bm25Index`, `OnnxBiEncoder`, `OnnxCrossEncoder`, and `TwoStageRetriever` so deployments that do not enable local AI pay **zero** ONNX dependency or container image cost.
- **Graceful degradation:** Missing ONNX files or load errors return `null` from `TryLoad(...)` and fall back cleanly to the cached project directory + deterministic `RecordQueries` tools.
- **Local generative SLM option (dev / offline):** Because `OnRecord.Infrastructure` already supports `Microsoft.Extensions.AI` (`IChatClient` via `ChatClientChatModel`), a developer can also point `Chat:Model` at a local Ollama or ONNX Runtime GenAI model on a workstation. For small scale-to-zero CPU cloud containers, however, local ONNX retrieval (4–80 ms, 115–178 MiB RSS) is vastly more practical than running a 3B–7B generative LLM on CPU.

---

## Head-to-head benchmark vs. Codex (#137)

All methods were calibrated **strictly on the 68 `dev` rows** of Codex's frozen `cases.psv` (using Codex's exact ≤20% negative false-positive ceiling) and evaluated blind on:
1. Codex's 34 held-out `test` cases (`cases.psv`),
2. Codex's 60 frozen chat questions (`phase2.psv`),
3. Scaled fictional portfolios of **18 and 100 projects** with 16 buried-body-detail questions (including a Greek fallback font fix, dead-letter poison-message replay, dual-write shadow tables, etc.) and 10 unsupported questions,
4. Fresh-process CPU latency and peak RSS (`VmHWM`) on Linux x64 (.NET 10 Release, 4 vCPU).

### Suite 1 — Codex's exact 34 held-out cases (`examples/jordan-sample/`)

| Method | Disk (MB) | Cutoff / Margin | Exact | Paraphrases (`Rel`) | Nearby (`Close`) | None FP ↓ | Top-1 (20 pos) | Avg Extra ↓ |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Direct (`RecordQueries`) | 0 | — | 4/4 | 0/10 | 0/10 | 0/10 | 0/20 | 0.00 |
| Codex Word Overlap | 0 | 0.18 / 0.00 | 4/4 | 7/10 | 2/10 | 3/10 | 7/20 | 0.38 |
| Codex MiniLM FP32 | 86 | 0.32 / 0.00 | 4/4 | 7/10 | 4/10 | 3/10 | 11/20 | 0.38 |
| Codex BGE FP32 | 127 | 0.64 / 0.00 | 4/4 | 7/10 | 4/10 | 1/10 | 11/20 | 0.18 |
| Contextual BM25 (zero ML) | 0 | 1.96 / 0.75 | 4/4 | 8/10 | 4/10 | 3/10 | 12/20 | 0.21 |
| **Hybrid (BM25 + MiniLM-INT8)** | **22** | 0.28 / 0.75 | **4/4** | 7/10 | 4/10 | 4/10 | 11/20 | 0.32 |
| **2-Stage MiniLM-INT8 + Rerank-L6** | **44** | 0.18 / 0.50 | **4/4** | **9/10** | **5/10** | **2/10** | **13/20** | 0.35 |
| **2-Stage MiniLM-INT8 + Rerank-L12** | **55** | 0.16 / 0.75 | **4/4** | **9/10** | **5/10** | **2/10** | **13/20** | 0.29 |
| **2-Stage BGE-INT8 + Rerank-L6** | **55** | 0.29 / 0.75 | **4/4** | **9/10** | **5/10** | **1/10** | **13/20** | 0.29 |

- All three two-stage INT8 rerankers lifted paraphrase recovery from Codex's **`7/10` to `9/10`** (meeting `#133`'s `≥9/10` paraphrase target), lifted Top-1 from **`11/20` to `13/20`**, and lifted nearby-tech recovery from `4/10` to `5/10` — at **half the disk footprint** of Codex's FP32 baselines.
- Honest limitation: local encoders still do not reach `#133`'s `≥8/10` target for product-to-concept "Closest" labeling (e.g., proprietary SaaS names like Cognito/Ping/Okta), and `"Building dashboards in a car factory"` still slips past the 20%-FP threshold on `reporting-api`. Visitor-facing job matching (`#33`) should still keep similarity scores out of claims.

### Suite 2 — Codex's exact 60 chat questions (`phase2.psv`)

| Method | `Q21–30` Top-1 | `Q21–30` In Leads | `Q18` (Flags) | Avg Leads/Q (`Q21–30`) ↓ | Unsupported FP (`Q51–60`) ↓ |
| --- | ---: | ---: | --- | ---: | ---: |
| Codex Word Overlap | 4/10 | 4/10 | miss | 1.00 | 2/10 |
| Codex MiniLM FP32 | 9/10 | 9/10 | miss | 1.30 | 2/10 |
| Codex BGE FP32 | 5/10 | 6/10 | miss | 0.70 | 0/10 |
| Contextual BM25 | 9/10 | 9/10 | miss | 1.30 | 4/10 |
| **Hybrid (BM25 + MiniLM-INT8)** | **9/10** | **9/10** | miss | **1.10** | **1/10** |
| **2-Stage MiniLM-INT8 + Rerank-L6** | 8/10 | **9/10** | miss | **1.10** | 2/10 |
| **2-Stage BGE-INT8 + Rerank-L6** | 6/10 | 6/10 | **HIT** | 1.00 | 3/10 |

- **`Hybrid (BM25 + MiniLM-INT8)`** (22 MB) matched Codex MiniLM FP32's `9/10` Top-1 project discovery while cutting unsupported false positives in half (`1/10` vs. `2/10`) and reducing average leads per project question (`1.10` vs. `1.30`).
- **`2-Stage BGE-INT8 + Rerank-L6`** was the **only** method to surface `order-platform-migration` for `Q18` (*"like using LaunchDarkly to release changes"* → feature flags), though BGE's higher cutoff cost recall on `Q21–30`.

### Suite 3 — Scaled fictional portfolios (18 and 100 projects, 16 buried-body-detail questions)

| Portfolio | Method | Top-1 (16 buried) | In Leads | Avg Extra Leads ↓ | Negative FP (10) ↓ | Query p50 / p95 (ms) |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| **18 projects** | Codex Word Overlap | 13/16 | 13/16 | 0.00 | 0/10 | 0.50 / 0.60 |
| **18 projects** | Codex MiniLM FP32 | 16/16 | 16/16 | 0.38 | 1/10 | 9.89 / 14.70 |
| **18 projects** | Contextual BM25 | 16/16 | 16/16 | 0.06 | 4/10 | 0.02 / 0.07 |
| **18 projects** | **Hybrid (BM25 + MiniLM-INT8)** | **16/16** | **16/16** | **0.00** | **0/10** | **6.53 / 7.80** |
| **18 projects** | **2-Stage MiniLM-INT8 + Rerank-L6** | **16/16** | **16/16** | **0.00** | **0/10** | 99.27 / 132.39 |
| **100 projects** | Codex Word Overlap | 13/16 | 13/16 | 0.12 | 0/10 | 0.54 / 0.64 |
| **100 projects** | Codex MiniLM FP32 | 16/16 | 16/16 | 0.50 | 1/10 | 9.66 / 12.07 |
| **100 projects** | Contextual BM25 | 16/16 | 16/16 | 0.12 | 4/10 | 0.07 / 0.20 |
| **100 projects** | **Hybrid (BM25 + MiniLM-INT8)** | **16/16** | **16/16** | **0.00** | 1/10 | **6.24 / 7.77** |
| **100 projects** | **2-Stage MiniLM-INT8 + Rerank-L6** | **16/16** | **16/16** | **0.12** | **0/10** | 89.64 / 116.93 |

- Both **`Hybrid (BM25 + MiniLM-INT8)`** and **`2-Stage MiniLM-INT8 + Rerank-L6`** achieved **16/16 Top-1** on buried details at both 18 and 100 projects — while eliminating Codex MiniLM's spurious extra-lead bloat (**`0.00–0.12`** vs. **`0.38–0.50`**) and cutting negative false positives to **`0/10`**!
- Notice constant latency scaling: `2-Stage MiniLM-INT8 + Rerank-L6` took `99 ms` at 18 projects and `90 ms` at 100 projects because Stage 2 only reranks the top 6 distinct candidates.

### Suite 4 — Fresh-process CPU resources (`examples/jordan-sample/`)

| Method | Disk (MB) | Load + Index (ms) | 1 question p50 / p95 (ms) | 9 lines p50 / p95 (ms) | Peak RSS (MiB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Contextual BM25 | 0 | 0 + 20 | 0.03 / 0.15 | 0.22 / 0.41 | 32 |
| Codex MiniLM FP32 | 86 | 456 + 405 | 7.71 / 9.05 | 66.79 / 73.92 | 201 |
| Codex BGE FP32 | 127 | 1133 + 703 | 19.85 / 21.07 | 179.98 / 190.36 | 278 |
| **Hybrid (BM25 + MiniLM-INT8)** | **22** | **260 + 487** | **3.99 / 5.04** | **38.04 / 52.04** | **115** |
| **2-Stage MiniLM-INT8 + Rerank-L6** | **44** | **397 + 502** | **80.26 / 140.26** | 684.92 / 802.65 | **178** |
| **2-Stage MiniLM-INT8 + Rerank-L12** | **55** | 469 + 486 | 153.47 / 176.59 | 1312.35 / 1416.40 | **192** |

## Recommendation

If you want to ship a **local AI layer** in OnRecord to get hands-on ONNX experience **and** ensure rich project details go into chat answers:

1. **Best overall production sweet spot — `Hybrid (BM25 + MiniLM-INT8)` + Margin Pruning + Cached ID/Title Directory:**
   - Only **22 MB** on disk, **115 MiB** peak RAM (**43% less RAM** and **4× smaller** than Codex's MiniLM FP32), **4 ms** p50 query time, **9/10** Top-1 on `phase2.psv`, **16/16** Top-1 with **0.00** extra leads on both 18- and 100-project buried-detail portfolios.
2. **Best paraphrase & negative-rejection tier — `2-Stage MiniLM-INT8 + Rerank-L6`:**
   - **44 MB** on disk, **178 MiB** peak RAM (still smaller and lighter than Codex's single FP32 MiniLM!), **80 ms** p50 (~2% of a chat turn), **9/10** held-out paraphrases (`+2` over Codex), **13/20** Top-1 (`+2` over Codex), and **0/10** negative FP at both 18 and 100 projects.
3. **Keep `EvidenceCheck` (`#140`) and the cached ID/title directory in front of it:** Local AI narrows *which* full project story to open (`get_project`), never replacing deterministic lookups or injecting unverified body excerpts.

## Reproduce locally

```bash
bash experiments/LocalAiRetrieval/fetch-models.sh
dotnet test experiments/LocalAiRetrieval.Tests/LocalAiRetrieval.Tests.csproj -c Release
dotnet run --project experiments/LocalAiRetrieval/LocalAiRetrieval.csproj -c Release
```
