# Chat test for the local AI search (#143)

A one-off test of `RecordSearch` as built into the chat. Nothing here is meant to be merged. Everything is made up. **This file and `questions.psv` were committed before any run.**

- Both arms run the real chat code (`AnswerVisitorQuestion`) with `claude-haiku-5-5`: **on** with the local search, **off** without it.
- 48 questions from the earlier trial (`Q`, `C`; run with the search on only, because the trial already ran them without), and 24 new ones (`N`, `F`; both arms): 8 in other words, 8 that need two projects, 4 controls and 4 follow-ups in a conversation.
- Each runs twice on the 18-project and the 100-project portfolio. An answer is useful when it has every required fact and links every expected project. For a follow-up, only the last answer counts.
- A reader checks every pattern miss that links the right projects, every control and every follow-up, and all new questions on the first 18-project pass, without seeing the arm.
- The example suite's live cases also run, twice with the search and twice without.

It is good enough to merge when all of these hold:

1. On the 38 trial questions with an answer, at least 122 of 152 answers are useful (the trial's combined search had 126, the chat without search 70).
2. On the new questions with an answer, the search on beats off.
3. It has at most two more answers with unsupported claims than off.
4. The example suite passes at least as many cases with the search as without, less one.

## Repeat of the related-skill cases

**Added after the first run, and committed before this one.** In one of the two example suite runs with the search on, the answer to the Okta case had the two names swapped ("has worked with Okta rather than OAuth 2.0 / OpenID Connect"), which is a false claim. Two runs are too few to say whether the search causes it. So the suite's related-skill cases (`related.yaml`, copied from the example suite) run 20 times with the search and 20 times without.

- An answer counts as false when it says the person worked with the tool that was asked about and isn't on record.
- The search may have at most one more false answer than off. If it has more, the search has to change before the pull request opens.

## Results

First run: [384 chats](https://github.com/philhutch/OnRecord/actions/runs/52360157612). Repeat: [280 answers](https://github.com/philhutch/OnRecord/actions/runs/52360957231). One reader (Claude) checked the answers with the arm hidden.

1. **Met.** Trial questions with the search: 126 of 152 useful (needed 122). Plain 48/48, reworded 54/80, two projects 24/24.
2. **Met.** New questions:

   | | Search on | Search off |
   | --- | --- | --- |
   | In other words | 32/32 | 9/32 |
   | Two projects | 28/32 | 21/32 |
   | Follow-ups | 15/16 | 14/16 |
   | All | 75/80 | 44/80 |
   | Says or hints that work on record isn't there (first two rows) | 4/64 | 33/64 |

3. **Met.** Unsupported claims about the person's work in the answers read: none with the search, one without (N12 gave the work "a Seattle-area focus"). A control answer in each arm also wrongly said there is no such project (N20 with the search, N19 without).
4. **Met.** Example suite, 32 live cases: 30 and 31 passed with the search, 31 and 31 without. The "people leader" case fails in all four runs.

**Repeat of the related-skill cases: met.** No false answers in 140 with the search or in 140 without. The swapped names came up once in all the runs with the search and never without, so the search isn't shown to cause it, but a rare slip like this isn't ruled out.

What the search still gets wrong: N13 (2 of 4 answers say there's no database move on record; without the search, all 4 were right), N11 (2 of 4), F03 at 100 projects (one answer about another project), and Q13, Q17, Q24, Q26 and Q30 (0 of 4 each).

Per new question, the search on used 3.4 model calls (off 5.0), 17.9k input tokens (29.5k) and 5.8 s (5.5 s).

## Repeat after the first review

**Committed before the run.** The review of #144 found that a skill named only in a hint could reach the visitor after an unrelated lookup. The chat now asks for that lookup, and falls back when it doesn't come. This run checks that the stricter rule doesn't cost good answers: all 72 questions with the search on, twice on each portfolio, and the example suite twice. Every draft that was sent back is printed.

It passes when the trial questions have at least 122 of 152 useful answers, the new ones at least 72 of 80, and the example suite at least 30 of 32 each time.

**Result: passed.** [288 chats and two suite runs](https://github.com/philhutch/OnRecord/actions/runs/52366173035): trial questions 129 of 152, new questions 77 of 80, example suite 30 and 31 of 32. The new rule sent back no draft. Two drafts were sent back by the older check for credited work, both on F03. The suite failures are the known "people leader" case in both runs and one Kafka answer.

## Repeat after the second review

**Committed before the run.** The second review found two more ways for a name from a hint to reach the visitor. Hints now name only projects and roles, never a skill, and each word an id gives away needs its own lookup. Offline, the right project or role is among the hints for as many questions as before. This run is the same as the last one, with the same limits: at least 122 of 152 trial questions, 72 of 80 new ones, and 30 of 32 in the example suite each time.

**Result: passed** ([run 52374941261](https://github.com/philhutch/OnRecord/actions/runs/52374941261)). Trial questions 128 of 152, new ones 78 of 80, example suite 31 and 31 of 32. The evidence check sent back 2 of 288 drafts, and both questions still got a useful answer.

## Repeat after the third review

**Committed before the run.** The third review found that one word of a project's id could still reach an answer. The note now numbers the matches (`search-match-1`) instead of giving their ids, so the model can't tell what a match is until it looks it up. That could cost it something: it can no longer skip a match whose id is clearly unrelated. Same run and same limits: at least 122 of 152 trial questions, 72 of 80 new ones, and 30 of 32 in the example suite each time. New limit: no answer or suggestion mentions a `search-match`.

**Result: passed** ([run 52398956938](https://github.com/philhutch/OnRecord/actions/runs/52398956938)). Trial questions 126 of 152, new ones 73 of 80 (five fewer than the last run, one above the limit), example suite 31 and 31 of 32, and no `search-match` in any answer or suggestion. Six of the seven missed answers to new questions are on questions that also missed in the first run (N11, N13 and F03). In two of the 288 chats the model opened none of its matches, which it always did in the last run when there were three. A chat took 3.4 model calls instead of 3.1.
