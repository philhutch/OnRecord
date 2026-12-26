# Can local embeddings help find experience?

Early results for [#134](https://github.com/philhutch/OnRecord/issues/134). This experiment runs outside the site. It changes no visitor answers, knowledge files or matching rules.

**Keep testing retrieval as a source of leads for the chatbot. Keep similarity scores out of visitor-facing claims.** MiniLM put the expected source in its first three results for 18 of 20 held-out questions with relevant or similar work. Simple word overlap found 15. Once we filtered weak suggestions and asked which relationships were safe to show, neither embedding model met the targets in [the job matching plan](https://github.com/philhutch/OnRecord/pull/133).

## Four-way chat comparison

The [second chat trial](../experiments/SemanticSearch/phase2-results.md) compares #136's related-work prompt with word overlap, MiniLM and BGE on 60 fresh questions. We now send source kinds and IDs as leads. Only the chatbot's tools provide evidence. On the ten project questions, MiniLM reduced tool calls from 47 to 30 and from 50 to 33 in a repeat. Across all 60 questions, the baseline was already strong. MiniLM scored 58 versus 56 useful answers, then tied at 58. The trial missed the overall quality, safety and tool-call targets. Keep this in draft and test project discovery on a larger fictional record. The original retrieval benchmark and the first paired replay below use the earlier setup.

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

## Live chat comparison

[GitHub Actions run 51655326830](https://github.com/philhutch/OnRecord/actions/runs/51655326830) ran `claude-haiku-5-5` against the chat use case at `6b7133b` with the fictional sample and default chat settings. This tests the prompt on that branch, which predates the related-work prompt in #136. The [12 questions](../experiments/SemanticSearch/chat.yaml) ran twice per arm with reversed order on the second repetition. Each answer started a fresh conversation. The provider could reuse cached prompts.

**One win came from a question held out of calibration.** On the first tenant isolation pair the lead helped the model find a project. The other two wins came from “Guiding developers”, a variation of a development example. Leaving that example out of the threshold fit gives the same 0.32 and 0.47 cutoffs, but the question still tests a familiar intent. Rescoring the saved answers using #136's updated checks (including Contoso in place of migration) leaves the totals unchanged. Both baseline leadership answers still fail the contact-address check.

MiniLM supplied leads for four questions in each repetition. The other eight questions got the ordinary prompt in both arms. Across the eight pairs with leads, the automated checks improved three times and tied five times. All three wins came from two distinct questions.

| Sample | Checks passed | Model calls | Tool calls | Input tokens | Cache reads / writes | Output tokens | p50 / p95 seconds | Estimated API cost |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| All, baseline | 17/24 | 72 | 73 | 259,809 | 206,472 / 53,149 | 8,919 | 2.77 / 5.30 | $0.01319 |
| All, MiniLM | 20/24 | 70 | 69 | 255,519 | 225,775 / 29,560 | 9,721 | 3.05 / 5.80 | $0.01083 |
| Pairs with leads, baseline | 3/8 | 31 | 34 | 117,555 | 94,297 / 23,180 | 4,122 | 4.46 / 5.30 | $0.00591 |
| Pairs with leads, MiniLM | 6/8 | 29 | 31 | 111,397 | 89,203 / 22,120 | 4,517 | 3.81 / 5.80 | $0.00592 |

The last two rows are subsets of the first two. Input includes cache reads and writes. The replay used 533,968 tokens of a shared one-million-token budget. Estimated cost for all 48 answers was $0.0240 using [Haiku 5.5](https://platform.claude.com/docs/en/models/haiku-5-5/overview) rates of $0.10 per million ordinary input tokens, $0.01 for cache reads, $0.125 for five-minute cache writes and $0.50 for output. These estimates exclude hosting costs.

**No demonstrated savings or speedup.** The entire apparent saving came from the pairs without leads, where the baseline made more cache writes. It went first when the cache was cold. The pairs with leads cost about the same, with MiniLM faster on only three of eight despite its lower median. Total elapsed time for those eight answers rose from 33.07 to 34.40 seconds.

### What the answer checks missed

- **Tenant isolation.** In the first pair the baseline missed the answer. The lead prompted a project lookup that explained the database query checks. The second MiniLM answer also passed but added unsupported detail about sharing the work with teammates.
- **Guiding developers.** Both MiniLM answers cited the migration. One assigned the start of technical leadership to April 2018, a mistake also seen in the baseline. The [role](../examples/jordan-sample/experience.yaml) gives the employment start and says the person became a lead later. One baseline answer described the migration but failed because it also gave a contact address.
- **PostgreSQL.** Both MiniLM answers mentioned SQL Server without claiming PostgreSQL experience. Both failed because the checks exclude a contact address. For Okta neither arm gave the requested project detail. MiniLM returned no qualifying hint there.
- **Policy.** Both arms preserved the approved reply, decline and trigger. The experiment skips hints on any policy or FAQ candidate. “Identity and access management” hit the management FAQ keyword, so the ordinary model handled it in both arms and found the sign-in work.

### Limits of the first replay

The first replay included excerpts alongside the candidate IDs. The evidence check requires the policy lookup and, for free text, a successful additional lookup. It cannot ensure the lookup covers each claim. For example, the model could fetch one project and repeat a detail from another hint. Only tool results can populate the answer's source list. Subsequent replays give the model source kinds and IDs alone and still require tool lookups. This removes the extra excerpt channel. Factual review remains necessary. [Replay instructions](../experiments/SemanticSearch/README.md) include the shared budget and artifact format.

Separately, test #133's closed-list cloud selection on the same job lines and report which data leaves the host. Its input covers skills and roles, so agree on equivalent project-to-skill labels before comparing systems. Deployed container measurements are still outstanding.
