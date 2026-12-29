# Job match trial

A one-off trial for [#33](https://github.com/philhutch/OnRecord/issues/33). It decides what the chat model reads when it looks for work related to the lines of a job posting. The plan is [`docs/job-match.md`](https://github.com/philhutch/OnRecord/blob/main/docs/job-match.md). This branch is never merged.

Everything here is made up: the person, the employers, the record and the postings.

## What is compared

| Version | The chat model reads |
| --- | --- |
| Everything | Every skill, role and project title, and every sentence of their descriptions |
| Shortlist | The same skills, roles and titles, but only the sentences that the local search picked for the posting's lines |
| Pointers | Everything, plus the numbers of the sentences that the local search picked for each line |

The rest of the prompt is the same (`Prompt.cs`). The model is `claude-haiku-5-5` with its default effort, without a cache. A posting goes out in one call, or its lines are [split over calls](#rules) that run at the same time.

## The record and the lines

- `build_record.py` writes the record: 20 projects, 60 skills and 155 sentences. With `100` it adds 80 smaller projects.
- `lines.yaml` has twelve postings with ten lines each: 30 lines the record shows in other words, 30 that only a description shows, 30 that ask for something similar, and 30 with nothing on record. Four questions about years aren't counted as found or missed, but what they show has to fit as well.
- The answers were written and committed before the first run, and so were these rules.
- Four postings (P09 to P12) are held back. Nobody looks at their answers while the prompt is being tuned.

## Rules

A line passes or fails by the table "What the cases pass and fail on" in the plan. The code turns the model's answer into rows first, by the plan's rules (`Picks.cs`).

**A sentence fits** when it names one of the line's skills, or when `lines.yaml` lists it for the line or the skill. Any other sentence is judged by a reader who sees only the line and the sentence, not which version picked it. Those answers go into `judged.yaml` with a reason, and count for every version. A sentence fits when it tells of the work the line asks for, or of similar work for a line that asks for something similar. One that only shares a word or a topic doesn't.

**A skill fits** when `lines.yaml` lists it for the line: as an answer, or under `alsoFine` when it isn't the answer but nobody would call it wrong. Any other skill is judged like a sentence. Sharing a project or a broad field, such as both being cloud, isn't enough. **A role fits** when it's under `roles`, and only a line that asks for years can show one.

**A line that asks for something similar** may have a skill called related only when `lines.yaml` lists it under `alsoRelated`. Those are the work itself and not another product, such as CI/CD for a build server.

**Backwards.** The second of the three runs asks each posting's lines from the last to the first. When the model swaps the evidence of two lines, both sentences are real, but each line has its own answers, so both lines fail. To test that, `best` with a shift of 1 gives every line the best answer of the next one: 10 of 270 still pass, all where two lines in a row ask for nearly the same, such as Bicep and Terraform.

**Which version is built** is decided on the record with 20 projects, over three runs of all twelve postings:

1. A version is out when it misses a limit in the plan's table, over all lines or over the held-back ones. That includes the last row: at least 8 in 10 of all the skills, sentences and roles it shows must fit, on every line, also those with nothing on record. It is also out when fewer than 19 in 20 postings are ready within 15 seconds. When a posting is split, its slowest call counts. A call that the provider refused because of its rate limit is sent again and isn't counted as slow.
2. Of the rest, the one that is right on the most lines wins, counting the first three kinds.
3. Versions within 3 lines in 100 of the best are equal. Of those, the one with the fewest tokens in wins.
4. If none is left, none is built, and the plan changes first.

The record with 100 projects shows whether a large record needs a different version.

**How many lines go in one call.** One posting of 60 lines, made from P01 to P06, is asked in calls of 60, 30, 20, 10, 6 and 4 lines that run at the same time, twice for each version and record. In the final round, each version uses the most lines at which all four of its runs were ready within 15 seconds. A shortlist holds the sentences that were picked for the whole posting, not only for the call's own lines, because the right one is sometimes picked for another line. This rule was written on 29 December, after the third round of tuning and before the first run of the long posting: with ten or eleven lines in one call, 6 of the 48 calls in that round had taken longer than 15 seconds.

**A miss by the search or by the chat model?** For the 30 lines that only a description shows, the results are split by where the search has the right sentence: in the line's own ten passages, only in another line's, or in none, which a shortlist doesn't send at all.

**The order of the projects** is checked without calls. "C# and" goes in front of every line that the record shows in other words or in a description, if a project that shows it also shows C#. The new order is built if such a project is among the first three on at least 10 more lines in 100 than with the newest first.

**The local search as a stand-in** is checked without calls too, on the lines without matching words. Its score is the lowest one, in steps of 0.01 from 0.20, at which at least 8 in 10 rows are right and at most 2 in 10 of the lines with nothing on record get one, on the postings that aren't held back. It is built only if, on the held-back lines, all three limits in the plan hold at that score.

## Running it

```sh
scripts/get-search-model.sh search-model
python3 experiments/JobMatchTrial/build_record.py record-20
dotnet build experiments/JobMatchTrial -c Release
dotnet run --no-build -c Release --project experiments/JobMatchTrial -- check search-model record-20
```

`check`, `prompt`, `best` and `score` make no calls. `run` needs `ANTHROPIC_API_KEY`, and runs in the **Live eval** workflow of this branch: `tuning` is one run of the eight postings that aren't held back, `final` is three runs of all twelve, `long` is the posting of 60 lines in 1, 2, 3, 6, 10 and 15 calls, and `example` is the posting in the plan's pictures, against the example person's record.

## Results

### The local search's own two jobs (29 December, no calls)

| | 20 projects | 100 projects |
| --- | --- | --- |
| A right project is among the first three, newest first | 14 of 45 | 7 of 45 |
| The same, closest first | 33 of 45 | 29 of 45 |

**The order:** closest first is built. It needed 10 more lines in 100, and got 42.

| On its own, held-back lines | Limit | 20 projects, score 0.43 | 100 projects, score 0.47 |
| --- | --- | --- | --- |
| Rows that are right | 8 in 10 | 5 of 7 | 3 of 5 |
| Lines with the work on record that get the right work | 4 in 10 | 5 of 18 | 3 of 18 |
| Lines with nothing on record that get a row | at most 2 in 10 | 0 of 9 | 0 of 9 |

**The stand-in:** it isn't built, because it misses two of the three limits. On the other eight postings the chosen score gave 16 right rows of 19, for 15 of 36 lines. No other score helps: a low one adds more wrong rows, and at 0.30 it still finds the work for only 8 of the 18 held-back lines.

69 sentences weren't in `lines.yaml` and are in `judged.yaml`. Four of them fit.

### Where the search has the right sentence (29 December, no calls)

For the 30 lines that only a description shows:

| | 20 projects | 100 projects |
| --- | --- | --- |
| In the line's own ten passages | 26 | 26 |
| Only in another line's ten | 3 | 1 |
| In no line's ten, so a shortlist doesn't send it | 1 | 3 |
| Its passage is ranked 1 to 3, 4 to 10, or lower | 23, 4, 3 | 18, 4, 8 |

So a shortlist can find at most 89 of the 90 lines with work on record, and 87 with 100 projects.

Of the ten held-back lines, nine rank 1 to 4 and one ranks 41, which only comes back through another line. With 100 projects, four of them rank 5, 15, 28 and 123. The lines were written before anyone looked at their ranks, and none was added or changed afterwards, because choosing lines by rank would favour one version.

### Tuning (29 December)

**First round,** one run of the eight postings that aren't held back. Most misses had nothing to do with what the model read:

- It often copied a skill's whole entry, such as "Bicep (also: arm templates)", and the code dropped it as an unknown name. The names are now in quotes, and the code takes what comes before a bracket.
- It sometimes gave the number of the sentence next to the one it meant. It now also gives the sentence's first four words. When the two don't agree, the words decide if exactly one sentence starts that way, and otherwise the sentence is dropped.
- It left out a line now and then. It now answers every line, also with nothing.
- It saw another language or method as something else entirely. The prompt now says that a different product, language, framework or method for the same job is close, and that sharing a word or a topic isn't enough.

With only the first of these changes, the same answers were right for 58, 58 and 59 of 60 lines (everything, shortlist, pointers), and for 58, 54 and 58 with 100 projects.

**Second round,** the same eight postings. Right for 58, 56 and 58 of 60 lines, and for 60, 56 and 60 with 100 projects. What was left:

- A few plain lines got nothing, such as "Making slow queries fast", although a skill on record says the same. The prompt spoke of skills that a line "already matched", and the model seems to have counted its own finds as matched. Every line now says what is on the page already, or "none".
- A skill sometimes came with a sentence that says too little, such as "Built warehouse, carrier and customer systems". The prompt now says to give the skill on its own then.

**Third round,** the same eight postings. Right for 60, 58 and 60 of 60 lines, and for 60, 57 and 58 with 100 projects. What was left is time: 1, 0 and 2 of the 8 calls took longer than 15 seconds, and with 100 projects 0, 0 and 3. So the long posting came next.

### How many lines go in one call (29 December)

One posting of 60 lines, twice for each version and record. In each cell: the seconds until all calls were ready, in the four runs, and how many of the 180 lines with work on record were right.

| Lines in one call | Everything | Shortlist | Pointers |
| --- | --- | --- | --- |
| 60 | 33, 33, 40, 41 (180) | 33, 37, 36, 39 (180) | 35, 41, 40, 44 (180) |
| 30 | 27, 24, 23, 23 (177) | 21, 22, 20, 21 (177) | 23, 28, 26, 28 (180) |
| 20 | 16, 15, 19, 18 (179) | 16, 17, 18, 17 (180) | 19, 23, 25, 22 (178) |
| **10** | **13, 11, 11, 15 (177)** | **11, 13, 11, 11 (179)** | 16, 13, 15, 20 (177) |
| 6 | 10, 9, 9, 11 (178) | 9, 11, 10, 8 (175) | 13, 11, 14, 16 (170) |
| 4 | 10, 9, 9, 11 (173) | 7, 10, 9, 11 (176) | 10, 11, 18, 12 (165) |

By the rule, "everything" and "shortlist" get ten lines a call. Their slowest runs took 14.99 and 12.5 seconds. No number was always quick enough for the pointers, so they get ten as well. Fewer than six lines a call is no quicker, because the model then thinks longer about each line. It also picks more that doesn't fit.

With 60 lines, a shortlist holds nearly every sentence of the smaller record, so it can't miss much here. The final round, with postings of ten lines, shows what it misses.

**Fourth round of tuning.** Two lines still got nothing now and then, "Java with Spring Boot" and "GraphQL", although the record has work that does the same job. The prompt now says to look for that. On the same eight postings, now with ten lines a call, 60, 59 and 58 of 60 lines were right, and 60, 57 and 59 with 100 projects. "Everything" picked nothing that doesn't fit, and its slowest posting took 10.8 seconds. The prompt stays as it is from here on.

### What the chat model reads (29 December)

The final round: all twelve postings, three times each. A posting of eleven lines went out in two calls, the others in one. Limits that were missed are in bold.

| Record with 20 projects, which decides | Limit | Everything | Shortlist | Pointers |
| --- | --- | --- | --- | --- |
| In other words, right | 81 of 90 | 89 | 88 | 88 |
| Only in a description, right | 81 of 90 | 90 | 87 | 89 |
| Similar, right as closest | 72 of 90 | 90 | 83 | 87 |
| Similar, called related | at most 9 of 90 | 0 | 1 | 3 |
| Nothing on record, but something was picked | at most 18 of 90 | 0 | 2 | 8 |
| The same, called related | at most 3 of 90 | 0 | 0 | 2 |
| Fits, of everything shown | 8 in 10 | 534 of 536 | 492 of 502 | 556 of 568 |
| Postings ready within 15 seconds | 35 of 36 | 36 | 36 | **34** |
| **Right, of the 270 lines with work on record** | | **269** | 258 | 264 |
| Right, of the 90 held-back ones among them | | 90 | 82 | 89 |
| Slowest posting | | 12.9 s | 14.0 s | 15.8 s |
| Tokens for a posting, in and out | | 9,762 and 2,442 | 6,006 and 2,441 | 10,082 and 3,177 |
| 1,000 postings cost, and with a warm cache | | $2.20, $1.34 | $1.82, $1.53 | $2.60, $1.73 |

| Record with 100 projects | Limit | Everything | Shortlist | Pointers |
| --- | --- | --- | --- | --- |
| In other words, right | 81 of 90 | 90 | 87 | 90 |
| Only in a description, right | 81 of 90 | 89 | **80** | 90 |
| Similar, right as closest | 72 of 90 | 89 | 86 | 86 |
| Similar, called related | at most 9 of 90 | 1 | 1 | 2 |
| Nothing on record, but something was picked | at most 18 of 90 | 0 | 1 | 6 |
| The same, called related | at most 3 of 90 | 0 | 1 | 0 |
| Fits, of everything shown | 8 in 10 | 538 of 540 | 484 of 495 | 550 of 556 |
| Postings ready within 15 seconds | 35 of 36 | 36 | 36 | **33** |
| **Right, of the 270 lines with work on record** | | **268** | 253 | 266 |
| Right, of the 90 held-back ones among them | | 90 | 83 | 89 |
| Slowest posting | | 13.0 s | 12.8 s | 16.1 s |
| Tokens for a posting, in and out | | 22,242 and 2,677 | 8,056 and 2,590 | 22,574 and 3,354 |
| 1,000 postings cost, and with a warm cache | | $3.56, $1.58 | $2.10, $1.81 | $3.93, $1.95 |

On the held-back lines alone, all three versions keep every limit, on both records.

**"Everything" is built, for records of both sizes.** The pointers are out, because they are too slow on both. A shortlist keeps every limit on the smaller record, but is right on 11 fewer lines, 4 in 100, and only 3 in 100 count as equal. On the larger one it also misses the limit for work that only a description shows.

- **A shortlist misses what the search doesn't send.** When the right sentence wasn't among those picked for the posting, it was never found: 0 of 3 with 20 projects, and 0 of 9 with 100. "Everything" found all twelve. Similar tools lose their sentence too. A line about a feature flag service got nothing in any run with 20 projects, because the sentences about switches and gradual releases weren't sent. "Building and releasing software automatically" got the right skill with a sentence about something else, because the one about the pipelines wasn't sent.
- **The pointers make the model work more, not better.** It wrote a quarter to a third more, took longer, and picked something for 8 and 6 of the 90 lines with nothing on record, where "everything" picked nothing at all. The search always points to something.
- **Nothing was made up.** In the 288 calls of the final round, no version named a skill, sentence or role that isn't on the list it got, and every sentence's number agreed with its first words.
- **Nothing was left out, cut off or tried again.** Since the second round of tuning, all 939 calls answered every line they got, also those with nothing to show, and none was cut off or needed a second try. A second try would have started a new clock in this program, so the times here say nothing about a posting that needs one.
- **Repeats.** "Everything" was right on 89, 90 and 90 of 90 lines in its three runs, and on 90, 89 and 89 with 100 projects. Asking the lines backwards, in the second run, made no difference.

**How much depends on the reader.** Some picks weren't in `lines.yaml`, and one reader judged them without seeing the version.

| Right, of 270 | Everything | Shortlist |
| --- | --- | --- |
| As judged, with 20 and with 100 projects | 269, 268 | 258, 253 |
| If all of those picks were right | 270, 269 | 266, 263 |
| If none of them was | 264, 260 | 240, 238 |

"Everything" is ahead each time. But if all of them were right, its lead would count as equal by the rules, and a shortlist would win because it sends less. On the smaller record, three more lines for the shortlist would be enough for that.

**The example person's posting.** The posting in the plan's pictures has thirteen lines and ran six times for each version. "Everything" picked OAuth 2.0 / OpenID Connect as the closest to Okta each time, with the sentence about sign-in, and found the sentence about feature flags and the one about a multi-tenant product. It gave nothing for Kafka and Terraform. The one weak pick was technical leadership, as the closest to "Clear written communication", in two of the six runs.

Ten more lines, from the plan's own examples, ran three times. All gave what the plan expects, with one exception: for "Azure SQL or another relational database", SQL Server came as the closest, where "related" would be right.

All the calls of this trial together cost about $2.20.
