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
