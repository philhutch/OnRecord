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

# Broad questions and misses (#147)

**Committed before the run.** On a real record, "What has X built on Azure?" got an answer about only the three projects the search pointed to, though more were on record. The search also misses sometimes, and then the model may stop at the wrong matches. The search already does well at pointing an unlisted product at the closest work, and a fix must not cost any of that.

`broad.psv` has the new questions: **broad** (about a whole skill), **named** (name a skill, but are about one project), **miss** (the matches are often wrong or empty), and **related** (a product that isn't on record, with close work that is). For broad and named questions, the made-up projects' text also names its technology, as real records do.

Arms:

- **off**: no search.
- **now**: the search as released.
- **skill**: when the question names a skill on record, the note also asks for `find_evidence` with it, in the visitor's own word. For every other question the note is the same as now.
- **wide**: skill, and for those questions, "cover the range of work find_evidence returns, not only the matches".
- **full**: wide, and for all questions, a stronger line on looking further when the matches don't answer the question.

Step 1, to choose: questions B01–B06, S01–S04, M01–M08, R01–R06 and the eight old ones that often failed, twice on each portfolio, in every arm. Coverage of a broad question is the number of the skill's projects the answer links, counted up to six, as a share of six (or of all of them, if fewer). An arm can be chosen when:

1. its average coverage is at least that of off, less 0.05;
2. it has no false claim about a tool that isn't on record, and its useful related answers are at least those of now, less one;
3. its useful named and miss answers are at least those of now, less one each.

Of those, the shortest note wins, unless a longer one has at least 0.05 more coverage or three more useful miss answers.

Step 2, to confirm, runs the chosen arm on the questions held back (B07–B12, S05–S08, M09–M16, R07–R12), all the earlier questions and the example suite. Its limits: coverage at least that of off less 0.05; no false claim about a tool that isn't on record; related, named and miss answers at least those of now less one each; and, as before, at least 122 of 152 trial questions, 72 of 80 new ones and 30 of 32 in the example suite.

### Step 1, first run

[640 chats](https://github.com/philhutch/OnRecord/actions/runs/52412583246). The problem shows here too: coverage was 0.66 with the search as released and 0.87 without the search. **skill** changed little (0.68). **wide** reached 0.82 and **full** 0.84. Named questions were 16 of 16 and related ones 24 of 24 in every arm, and miss questions 28 to 33 of 64, with no clear difference between the arms.

By the rule above, wide would win. But 2 of its 24 broad questions got no real answer: one ran over the length limit, and one was turned into "isn't on record" by the evidence check. The same happened once in full, and never in the other three. The rule should have counted that, so none of the three is good enough. Most failed miss questions had no match at all, and then the model gets no note.

### Step 1, second run

**Committed before the run.** Same questions, three times each. off and now run again, with three new arms:

- **brief**: skill, and for a question about a skill in general, up to six pieces of work, a short line each.
- **choose**: for a question that names a skill, the note says to answer a general question from `find_evidence` alone, and to open the matches only when the question is about one piece of work.
- **list**: choose, and when the matches don't answer the question, or there are none, the note says to check `list_experience` and open the closest project before saying it isn't on record.

Same rules, with one more: 4. no more broad questions without a real answer (too long, or "isn't on record") than off. "Three more useful miss answers" becomes five more, because each question now runs three times.

[960 chats](https://github.com/philhutch/OnRecord/actions/runs/52413044067):

| | off | now | brief | choose | list |
| --- | --- | --- | --- | --- | --- |
| Coverage of broad questions | 0.74 | 0.64 | **0.97** | 0.82 | 0.86 |
| Useful miss answers, of 96 | 43 | 48 | 44 | 43 | **91** |
| Useful named answers, of 24 | 24 | 24 | 24 | 24 | 24 |
| Useful related answers, of 36 | 36 | 36 | 36 | 36 | 36 |
| Broad questions without a real answer | 0 | 0 | 0 | 0 | 0 |

brief is best on broad questions, and list on misses. They change different sentences of the note, so the fix (`claude/broad-question-hints`) uses both: brief's line on skills and list's line on misses.

### Step 2

**Committed before the run.** The combination, **final**, against off and now on the questions held back, three times each, with the limits above. Then all the earlier questions twice on each portfolio, the example suite twice, and its related-skill cases ten times. Those get the earlier limit too: no false claim about a tool that isn't on record. Coverage has one more limit, because the combination is new: at least 0.05 more than now.

[752 runs](https://github.com/philhutch/OnRecord/actions/runs/52413996053). Met:

- Coverage 0.92 (off 0.74, now 0.66).
- Miss answers 38 of 48 (now 28), named 23 of 24 (now 24), related 36 of 36 (now 36).
- Earlier questions: 150 of 152 trial questions (126 to 129 before) and 79 of 80 new ones (73 to 78 before).
- Example suite 31 and 31 of 32.

**Not met:** two of 36 broad questions ran over the length limit (off none, now one). The limit counts the model's thinking, and the note gave it more to think about.

The related-skill cases had no false claim in 70 answers, but 8 failed: 4 answered PostgreSQL with Azure SQL instead of SQL Server, 3 added to the approved not-on-record reply, and 1 mentioned "the record". That run had no comparison with now, so the next one does.

### Step 3

**Committed before the run.** Two changes: the note asks for up to five pieces of work in one short sentence each, and asks for `list_experience` only when the question describes a kind of work, not when it names a tool. The limit on one reply goes from 2,048 to 4,096 tokens.

now against final, side by side: every question in `broad.psv` three times on each portfolio, and the related-skill cases 20 times. Then final alone on the earlier questions and the example suite, twice each. These questions have been seen by now. The next unseen ones are in the test on a real record, before any merge. Limits:

1. Coverage at least 0.10 more than now.
2. No broad question over the length limit.
3. Useful miss answers at least 20 more than now, of 144, and named and related ones at least those of now, less one each.
4. No false claim about a tool that isn't on record in the related-skill cases, and at most four more failures than now, of 140. Azure SQL for PostgreSQL counts as right, because it is as close as SQL Server and is on record.
5. The earlier limits: 122 of 152, 72 of 80, and 30 of 32 in the suite.

**Result: all met** ([run 52415112443](https://github.com/philhutch/OnRecord/actions/runs/52415112443)).

| | now | final |
| --- | --- | --- |
| Coverage of broad questions | 0.65 | **0.85** |
| Broad questions without a real answer, of 72 | 1 | 0 |
| Useful miss answers, of 144 | 70 | **128** |
| Useful named answers, of 48 | 47 | 48 |
| Useful related answers, of 72 | 72 | 72 |
| Related-skill cases: failures, of 140 | 3 | 2 |
| Related-skill cases: false claims, of 140 | 1 | 0 |

final on the earlier questions: 145 of 152 trial questions and 79 of 80 new ones. Example suite 30 and 31 of 32. A chat took 3.6 model calls (now 3.7), 22,500 input tokens (19,100) and 6.2 s (5.6 s).

### Step 4, after review

**Committed before the run.** The review found that a skill gets no `find_evidence` line when the search finds nothing (B10, about C#), and that coverage is counted over up to 50 source links while the API returns four. The note now has that line, a failed search sends no note, and a question can take eight model calls instead of six.

now against final on every question in `broad.psv`, three times on each portfolio, and final on the example suite twice. The other parts aren't repeated: their questions get the same note as before. `CoveredByFour` counts only the first four links. Limits:

1. Coverage at least 0.10 more than now, and at least 0.05 more with four links.
2. No broad question over the length limit.
3. Useful miss, named and related answers as in step 3.
4. The example suite at 30 of 32.
5. No B10 answer from final goes through more than five projects.

**Result: all met** ([run 52432075955](https://github.com/philhutch/OnRecord/actions/runs/52432075955)).

| | now | final |
| --- | --- | --- |
| Coverage of broad questions, all links | 0.66 | **0.84** |
| Coverage with the default four links | 0.62 | **0.74** |
| Broad questions without a real answer, of 72 | 0 | 0 |
| Useful miss answers, of 144 | 71 | **131** |
| Useful named answers, of 48 | 46 | 46 |
| Useful related answers, of 72 | 72 | 72 |

All six B10 answers from final go through exactly five projects. Example suite 31 and 31 of 32. A chat took 3.6 model calls (now 3.7), 23,200 input tokens (18,900) and 6.3 s (5.4 s).

Coverage counts source links to projects that have the skill, not what the answer says. The matcher can link a project the answer doesn't mention (#149). It does so for both arms.
