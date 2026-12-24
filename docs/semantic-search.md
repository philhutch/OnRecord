# Can local embeddings help find experience?

Early results for [#134](https://github.com/philhutch/OnRecord/issues/134). This experiment runs outside the site. It changes no visitor answers, knowledge files or matching rules.

**Keep testing retrieval as a source of leads for the chatbot. Keep similarity scores out of visitor-facing claims.** MiniLM put the expected source in its first three results for 18 of 20 held-out questions with relevant or similar work. Simple word overlap found 15. Once we filtered weak suggestions and asked which relationships were safe to show, neither embedding model met the targets in [the job matching plan](https://github.com/philhutch/OnRecord/pull/133).

## What happened on the 34 unseen cases

| Method | Exact skills retained | Paraphrases found | Similar work found and labelled closest | Suggestions where nothing fits ↓ |
| --- | ---: | ---: | ---: | ---: |
| Design target | 4/4 | ≥9/10 | ≥8/10 | ≤2/10, all closest |
| Direct skills and aliases | 4/4 | 0/10 | 0/10 | 0/10 |
| Direct + word overlap | 4/4 | 7/10 | 2/10 | 3/10 |
| Direct + MiniLM | 4/4 | 7/10 | 3/10 | 3/10 |
| Direct + BGE | 4/4 | 7/10 | 3/10 | 1/10 |

The direct baseline is `RecordQueries.MatchRequirements` on a whole line. The existing chatbot can already use tools to find other evidence. **This table measures retrieval only.** We deliberately chose paraphrases and nearby technologies without an exact term for the target. In a mixed line, a correct C# hit earns no credit for finding the other skill. Exact skills, projects and evidence status stayed identical to the baseline on all 102 inputs.

| Method | Paraphrase in raw top 3 | Similar work in raw top 3 | Cutoffs to show / mark related |
| --- | ---: | ---: | ---: |
| Word overlap | 9/10 | 6/10 | 0.18 / 0.35 |
| MiniLM | 10/10 | 8/10 | 0.32 / 0.47 |
| BGE | 8/10 | 7/10 | 0.64 / 0.71 |

The first table allows either label for a paraphrase, as #133 specifies. MiniLM actually labelled the expected source “Related” on only three of them, BGE on one. Both found four nearby technologies after filtering and overclaimed one. A hit can coexist with irrelevant suggestions. See [all held-out picks](../experiments/SemanticSearch/results.md).

- Both found the tenant sign-in project for “C# and mapping directory groups to application roles”. MiniLM also found Entity Framework Core for “C# and an ORM”. BGE returned no extra source there.
- Both marked Azure SQL as “Related” for Cloud SQL for MySQL administration. The record only supports a comparison between different products.
- BGE proposed Azure SQL for RabbitMQ. MiniLM proposed the reporting project for dashboards in a car factory.
- On the development examples both found the sign-in work for “C# and identity and access management”, returned a leadership lead for “Guiding other developers”, found database work for “PostgreSQL or MySQL”, and returned nothing for “Fluent in French”. Both missed the intended connection for Okta at the chosen cutoffs.

## How we tested

The [labels](../experiments/SemanticSearch/cases.psv) were committed before running the models. There are 68 development and 34 held-out lines on the same fictional [Jordan Sample](../examples/jordan-sample/) snapshot from `cf404e7`. This is a small, hand-labelled smoke test. Ten examples per main category means one case changes a rate by ten percentage points. The labels reflect judgement, especially for nearby technologies. Recheck them independently and use fresh cases for future tuning.

The index covers eight skills, two roles and three projects. Skill names include aliases and notes. Project summaries, paragraphs and bullets are separate passages. We take the highest scoring passage per source, exclude skills already returned directly and rank up to three more sources. The word control uses binary word vectors on the same passages to measure the gain from searching more text alone. Scores use cosine similarity. Each process rebuilds the index from the selected model and published record.

For each method, scan cutoffs in 0.01 steps on development cases only. Maximize the number of expected sources recovered within three picks, allowing suggestions on at most 20% of empty cases. Break ties with fewer unlabelled picks, then the higher cutoff. A second cutoff tests whether stronger scores can identify paraphrases while giving no strong label to an empty case and at most 10% to near matches. This is an experimental classification rule. A qualifying “closest” row must include the expected source and no strong label. This separation failed to generalize reliably.

## CPU measurements

One Release run, Debian 13 x64, AMD EPYC 9V74, two CPUs by quota, 8 GiB limit, one ONNX thread, .NET SDK 10.0.405. Each method ran in a fresh process. Warm timings cover 50 sequential repetitions, in milliseconds. Nine lines approximate a parsed posting. No HTTP, parsing, cloud reasoning or concurrent visitors are included.

| Method | Model load + index (ms) | One question p50 / p95 | Nine lines p50 / p95 | Peak process MiB |
| --- | ---: | ---: | ---: | ---: |
| Direct | 0 + 0.1 | 0.035 / 0.114 | 0.27 / 0.35 | 58 |
| Word overlap | 0 + 8 | 0.105 / 0.285 | 0.77 / 1.64 | 61 |
| MiniLM | 534 + 260 | 6.26 / 8.05 | 44.66 / 52.73 | 224 |
| BGE | 530 + 492 | 14.30 / 19.48 | 128.07 / 154.05 | 313 |

Loading the record added 209–337 ms. A framework-dependent Linux x64 publish compared with OnRecord.Evals added 53.8 MiB of dependency files. Including one model and vocabulary gives about 140 MiB extra for MiniLM or 181 MiB for BGE before compression. The current production image includes neither. Container cold starts and image growth in a deployed host remain unmeasured.

## What remains

[Run instructions and paired chat replay](../experiments/SemanticSearch/README.md). The offline replay skips hints whenever a policy or FAQ candidate exists. This protects approved routes but also skips “identity and access management” because “management” is an FAQ keyword. The normal chatbot can still use its tools.

Compare the same chat build with and without leads. Review the actual answers and measure model rounds, cache use, tokens, cost and latency. Include the inexpensive word control. Additional context can increase token costs and affect caching. No live savings are established. Separately, test #133's closed-list cloud selection on the same job lines and report which data leaves the host. Its input covers skills and roles, so agree on equivalent project-to-skill labels before comparing systems. Keep the issue open until those comparisons are in.
