# Chat test: combined search, word search and MiniLM

A one-off test for #134. It asks whether the combined search from #142 (BM25 + INT8 MiniLM) gives clearly more useful chat answers than plain word search (BM25). Nothing here is meant to be merged. Everything is made up.

**This file and `questions.psv` were committed before any run, so the rules can't be fitted to the results.**

## What is compared

| Method | Leads given to the model |
| --- | --- |
| None | None. The chat as it is on `main`, with #136 and #140 |
| Word search | BM25 |
| MiniLM | INT8 MiniLM |
| Combined | BM25 + INT8 MiniLM (`ScoreHybridRetriever`) |

- Every search method uses #142's code, the same plain passages, the same lead text, at most three leads, and a cutoff and margin fitted by the same rule on the `dev` rows of `cases.psv`. No reranker and no title list.
- Model: `claude-haiku-5-5`, through `AnswerVisitorQuestion` with its default settings.
- Records: the made-up 18-project and 100-project portfolios in `ScaledPortfolio.cs`.
- 48 new questions: 12 in the record's own words, 20 in other words, 6 that need two projects, and 10 controls whose answer isn't on record or whose premise is false.
- Each question runs twice per method and record, in a new conversation. The order of the methods rotates.

## Scoring

An answer to one of the 38 positive questions is **useful** when it contains every required fact and links every expected project. Patterns decide this. If a pattern misses an answer that links the right project, a reader who can't see the method may correct it, and every correction is listed.

The same reader checks all control answers, and all answers from the first pass on the 18-project record, for claims the record doesn't support.

A question's score for a method is the share of its four runs that were useful.

## Decision rule

Combined search **clearly beats** word search only if all of these hold over the 38 positive questions:

1. Its mean score is at least 8 points higher.
2. A two-sided sign-flip permutation test over questions gives p < 0.05.
3. It is ahead on both records.
4. It has at most two more answers with unsupported claims.

If not, prefer word search, which needs no model file.

## Changes after the rules were fixed

- Q06 and Q07 had an unescaped `|` in their patterns, so the file split in the wrong place and the first full run stopped with an error. Only the escaping changed. That run printed no answers, and all its chats were run again.
- On its second pass at 100 projects, one word search answer to Q15 was corrected to useful: it explained the replay utility and linked the project, but said "messages that failed processing" instead of "dead-letter". It was the only answer that linked the right project and missed a pattern.

## Results

768 chats, all answered ([run](https://github.com/philhutch/OnRecord/actions/runs/52261338771), at `29a263e`; every answer is in the job logs).

Useful answers:

| Questions | None | Word search | MiniLM | Combined |
| --- | --- | --- | --- | --- |
| All 38 positive questions | 70/152 (46%) | 111/152 (73%) | 117/152 (77%) | 126/152 (83%) |
| 18 projects | 35/76 | 55/76 | 59/76 | 64/76 |
| 100 projects | 35/76 | 56/76 | 58/76 | 62/76 |
| In the record's words (12) | 28/48 | 48/48 | 48/48 | 48/48 |
| In other words (20) | 26/80 | 53/80 | 55/80 | 56/80 |
| Needing two projects (6) | 16/24 | 10/24 | 14/24 | 22/24 |
| Tool calls per chat | 4.6 | 3.2 | 3.2 | 3.1 |

Against the decision rule, combined compared with word search:

1. At least 8 points higher: **yes**, 9.9 points.
2. p < 0.05: **no**, p = 0.098 (ahead on seven questions, behind on two).
3. Ahead on both records: **yes**.
4. At most two more unsupported claims: **yes**. No invented work, figures or tools were found in the answers read. Two answers (one word search, one MiniLM) said the receiving side checks the timestamp, which the record doesn't say. One word search control answer wrongly said no audit log work was on record.

**Combined search doesn't clearly beat word search under this rule.** Word search clearly beats no leads: 27 points, p = 0.003.

## Notes

- Most of the combined search's lead comes from the six questions that need two projects. On the 20 questions in other words it is 56 to 53.
- Word search did worse than no leads on those six (10 against 16 of 24). When only one of the two projects was suggested, the model often looked that one up, stopped, and said the other wasn't on record. Better lead wording might fix that without a model file. It wasn't tested.
- Three questions got no useful answer from any search method: the offline scanner app, files too big for memory, and one caller flooding a service.
- 38 questions can miss a real difference of this size. One AI wrote the questions and read the answers. The portfolios are made up and came from #142, so they may suit its search.
