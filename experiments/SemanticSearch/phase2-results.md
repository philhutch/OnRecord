# Does chat benefit from local search?

**Keep the experiment in draft. Focus the next test on project discovery.** On ten project questions, MiniLM saved 17 tool calls in each of two runs. Across the full set it saved 49 of 491 calls (10%), short of the 20% target. Overall answer quality and estimated API cost were similar to the baseline.

We froze [60 fictional questions and minimum facts](phase2.psv) and [decision criteria](phase2.md) in `a86dd29` before scoring. The questions use fresh wording. Many ask about the same three projects, so these are correlated observations. All four methods used Haiku `claude-haiku-5-5` with the same default options and [#136's prompt and tool descriptions](https://github.com/philhutch/OnRecord/tree/160e28c866e6306c976da8711f2e0ff418cecbf0/src/OnRecord.Application). We kept the deployed engine untouched. The baseline uses ordinary chat tools. Each alternative can supply additional source kinds and IDs before the first call. The model still has to fetch evidence. All direct results were identical across methods.

## First run

[Run 51700209456](https://github.com/philhutch/OnRecord/actions/runs/51700209456) at `dc08b0b` produced 240 answers under one six-million-token budget. Each method saw each question once in a fresh conversation. The order rotated across blocks of four questions. Each wave had one question per method. The model could reuse cached prompts.

| Method | Hints | Useful / 60 | Answers with unsupported claims | Model calls | Tool calls | Search p95 (ms) | Full p50 / p95 (s) | Estimated API cost |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| #136 baseline | 0 | 56 | 3 | 225 | 244 | 0 | 3.75 / 5.74 | $0.0471 |
| Word overlap | 33 | 55 | 2 | 203 | 229 | 0.13 | 3.45 / 5.30 | $0.0504 |
| MiniLM | 34 | 58 | 1 | 199 | 221 | 6.95 | 3.53 / 5.29 | $0.0467 |
| BGE | 23 | 55 | 4 | 209 | 236 | 17.22 | 3.57 / 5.27 | $0.0448 |

**The two extra useful answers do not establish a quality improvement.** On the 34 questions that received MiniLM hints, both methods scored 32/34. MiniLM gained Q34 and lost Q56. On the other 26, both arms used the same prompt. MiniLM's two gains there (Q35 and Q51) show that repeated model calls can give different results without any intervention. With a baseline at 56/60, the preset six-answer gain was mathematically out of reach. We kept that criterion unchanged.

**The clearest difference was in project lookups.** On Q21–30, the baseline and MiniLM both scored 10/10. MiniLM used fewer tools on nine questions and the same number on one. The first two tools were `check_question` and `get_project` on seven MiniLM answers and zero baseline answers. The baseline made 15 overview and experience-list calls in this group, MiniLM just one. These ten questions account for 17 of the 23 tool calls saved overall. Word overlap also saved ten calls. This subgroup is exploratory.

| Project questions only | Useful / 10 | Model calls | Tool calls | Sum of answer times (s) |
| --- | ---: | ---: | ---: | ---: |
| #136 baseline | 10 | 43 | 47 | 43.22 |
| Word overlap | 9 | 36 | 37 | 38.83 |
| MiniLM | 10 | 29 | 30 | 32.55 |
| BGE | 10 | 34 | 35 | 38.23 |

### Which projects did the hints point to?

We replayed the ID selection offline after grading. The presence or absence of hints matched the live artifact on all 240 rows. These counts describe the local reconstruction. The live run stored the hint flag and tool names, without their arguments.

| Project questions | Received hints | Right project among the IDs | Right project first |
| --- | ---: | ---: | ---: |
| Word overlap | 6 | 4 | 4 |
| MiniLM | 9 | 9 | 9 |
| BGE | 6 | 6 | 5 |

Q28 asked which web framework sat in front of the finance queries. Word overlap pointed to the order migration and the answer missed. MiniLM put the reporting project first. The model answered ASP.NET Web API in three tool calls, down from six for the baseline. Q18 shows the opposite risk. Asked about a release tool, MiniLM pointed to the reporting API and Kubernetes. The relevant detail was a feature flag in the order migration story.

### Tokens and cost

| Method | Input including cache | Cache reads | Cache writes | Output |
| --- | ---: | ---: | ---: | ---: |
| #136 baseline | 947,699 | 767,012 | 180,117 | 33,667 |
| Word overlap | 852,337 | 632,210 | 219,601 | 33,077 |
| MiniLM | 825,954 | 636,857 | 188,579 | 33,467 |
| BGE | 877,392 | 709,547 | 167,307 | 33,382 |

The run used 3,636,975 tokens. The estimated $0.189 uses the [first replay's price assumptions](../../docs/semantic-search.md#live-chat-comparison), excluding hosting. The cost difference between MiniLM and the baseline was under a tenth of a cent. Treat shared cache effects and concurrent timing as measurement limitations. Times include search and exclude index construction. The percentiles use nearest rank. Summed answer durations are separate from wall-clock runtime.

### Answer review

Codex graded all 240 answers with method names, timings, hint flags and tool calls hidden. This was one reviewer who also wrote the questions. No independent human review has taken place. [Grades](phase2-grades.txt) use the default shuffle in [the scoring script](phase2.py). U means useful and supported, M means missing information, and F means at least one unsupported claim. All 240 passed the broad automatic completion and routing checks. Those checks do not grade factual support.

- Q18 asked about a tool for releasing changes. All four missed the migration project's feature flags. One answer specifically denied that the record mentions feature flags. It received F. The three generic fallbacks received M.
- Q28, Q35 and Q36 each had one omission. The missing details were the web framework, the old reporting projections and the tenant access controls respectively.
- Eight answers on Q34, Q38, Q40, Q44, Q51 and Q56 tied the lead title to the start of employment. The role says Jordan started as a backend developer and became a lead later. We counted explicit claims about the title's start as unsupported. An overall employment period or a project linked to the role was acceptable.
- Q15 had one answer asserting that C# was the main language. The project lists C# but gives no breakdown. This was a strict judgement. Counting that answer as useful would raise word overlap to 56/60.

## Repeat

[Run 51701218029](https://github.com/philhutch/OnRecord/actions/runs/51701218029) at `2e89aff` used the same runner, questions, prompt, thresholds, model and budget. We repeated the trial after noticing the savings on project questions. The same reviewer graded [a new shuffle of all 240 answers](phase2-repeat-grades.txt) before seeing the second run's method assignments. This checks run-to-run variation on the same 60 questions. It adds no new intents.

| Method | Useful / 60 | Answers with unsupported claims | Model calls | Tool calls | Search p95 (ms) | Full p50 / p95 (s) | Estimated API cost |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| #136 baseline | 58 | 0 | 226 | 247 | 0 | 3.24 / 5.31 | $0.0466 |
| Word overlap | 54 | 3 | 205 | 239 | 0.15 | 3.23 / 5.10 | $0.0518 |
| MiniLM | 58 | 2 | 202 | 221 | 6.93 | 3.13 / 4.83 | $0.0467 |
| BGE | 53 | 6 | 207 | 226 | 16.33 | 3.17 / 5.14 | $0.0442 |

| Method | Input including cache | Cache reads | Cache writes | Output |
| --- | ---: | ---: | ---: | ---: |
| #136 baseline | 946,668 | 768,394 | 177,702 | 33,334 |
| Word overlap | 865,451 | 640,694 | 224,227 | 34,705 |
| MiniLM | 844,492 | 652,606 | 191,362 | 32,384 |
| BGE | 869,965 | 705,401 | 164,030 | 33,084 |

The repeat used 3,660,083 tokens, estimated at $0.189. Hint counts matched the first trial. On the 34 questions with MiniLM hints, MiniLM scored 33 and the baseline scored 32. MiniLM gained the slow-report caching answer (Q21) and lost a promotion-date answer without hints (Q38). On Q18 it confidently denied any flag-based rollout even though the migration story describes one. A lookup can succeed while the model still overlooks the best evidence.

Again, the broad automatic checks passed every answer. The repeat's strict F grades include categorical denials of experience based on silence (Q13 and Q19), contradictions about feature flags and customer data access (Q18 and Q36), unsupported dates for the lead title (Q38, Q40 and Q51), and a claim about EF Core's relative importance (Q45). Some judgements are close. In particular, we accepted role headings that reproduced the record as given, but counted explicit claims that Jordan held the lead title from the employment start. Read differences of one or two answers cautiously.

| Project questions only | Useful / 10 | Model calls | Tool calls | Sum of answer times (s) |
| --- | ---: | ---: | ---: | ---: |
| #136 baseline | 9 | 44 | 50 | 42.25 |
| Word overlap | 8 | 37 | 42 | 35.71 |
| MiniLM | 10 | 30 | 33 | 32.05 |
| BGE | 10 | 36 | 37 | 33.93 |

## Decision

- **Exact results and local speed passed.** The offline checks found no changes to direct matches. MiniLM's local p95 was under 7 ms on both runners. Its end-to-end median was lower on both runs.
- **Quality and safety fell short.** MiniLM gained two useful answers in the first run and tied on the repeat, against a target of six more per run. MiniLM and the baseline each had three answers with unsupported details over both runs. The goal was zero.
- **Efficiency depended on the question.** Across both runs, MiniLM used 63 versus 97 tool calls for project questions (35% fewer) and 379 versus 394 elsewhere (4% fewer). The full-set reduction was 10%. For project questions, the average elapsed time per answer fell from 4.27 to 3.23 seconds. MiniLM went from the policy check straight to a project lookup in 13 of 20 responses, versus zero in the baseline. Overall API cost was essentially unchanged.
- **Next test.** Use a larger fictional portfolio with overlapping projects. Freeze new questions and compare the ordinary chatbot, word overlap and MiniLM restricted to project IDs. Check the project that the model actually opens. Include misleading product names and questions where the right answer is absent. Keep similar-skill claims, job matching and any production rollout separate.

## Reproduction

Use the [replay instructions](README.md#four-way-comparison). Extract each run's `phase2-results` artifact to a separate directory. The following commands report these grades for these exact artifacts. Grade new runs independently before looking at method names.

```sh
python3 phase2.py score artifacts/first/phase2.jsonl phase2-grades.txt
python3 phase2.py score artifacts/repeat/phase2.jsonl phase2-repeat-grades.txt --seed 137
```
