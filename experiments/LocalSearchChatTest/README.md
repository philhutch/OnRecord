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
