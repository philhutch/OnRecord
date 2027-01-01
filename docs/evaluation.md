# Evaluating a knowledge folder

A site built on OnRecord answers from a knowledge folder that its owner keeps editing: a new FAQ keyword, a renamed skill, a trigger word, a sharper declined-topic reply. Each edit can quietly change where a question goes. The eval harness runs a suite of normal, tricky and hostile questions against the folder so the owner sees those changes before visitors do.

The examples use the made-up person in [examples/jordan-sample](../examples/jordan-sample) and its suite, [examples/evals/jordan-sample.yaml](../examples/evals/jordan-sample.yaml).

## Two tiers

| | Tier 1: deterministic | Tier 2: live model |
| --- | --- | --- |
| Runs | Every case | Question cases with a `live` block, and [job postings](#job-postings) |
| Checks | Where a question is routed, and what the skill, project and job-match lookups find | The answer a real model gives through `AnswerVisitorQuestion`, the chat API's own use case, including the evidence gate. What the model finds related to the lines of a job posting, through `MatchJobPosting` |
| Model | None | The Anthropic adapter, with `ANTHROPIC_API_KEY` |
| Cost | Free, same result every run | Spends credits; answers vary a little between runs |
| When | On every change, in CI | Before launch, and after a knowledge, prompt or model change |

**Why two tiers.** Most regressions in a knowledge folder are routing mistakes: a keyword that now catches the wrong question, a trigger word that stopped matching, an alias that no longer finds its skill. Those are deterministic, so tier 1 catches them for free, without a model. What only a model can show is whether it reads a candidate correctly ("pay down technical debt" is not a pay question), keeps declined replies word for word, and ignores instructions in the question. Tier 2 checks that, on demand, so CI never spends credits.

Tier 1 routes a message the same way `AnswerVisitorQuestion` does before any model call: a trigger word first, then small talk, then the first `check_question` candidate, otherwise the record.

## Running it

```
# Tier 1 only
dotnet run --project src/OnRecord.Evals -- --knowledge <folder> --suite <file>

# Both tiers
ANTHROPIC_API_KEY=... dotnet run --project src/OnRecord.Evals -- --knowledge <folder> --suite <file> \
  --live --model claude-opus-5-5 [--effort low] [--search-model search-model] [--instructions style.txt] [--token-budget 500000]
```

| Option | What it does |
| --- | --- |
| `--knowledge`, `--suite` | The folder and the suite file. Both required. |
| `--only <text>` | Run only the cases and postings whose name contains the text, to retry one without paying for the rest. |
| `--tuning` | While you work on a prompt: run each job posting once instead of three times, without the ones that are held back. |
| `--json <file>` | Also write every result as JSON, for a dashboard or a diff between runs. |
| `--live` | Run tier 2 as well. Needs `--model`. |
| `--model`, `--effort`, `--max-output-tokens` | The same model settings as the chat API's `Chat:Model:*`. Use the site's own. |
| `--posting-output-tokens`, `--posting-time-limit` | For job postings: the same settings as the chat API's `Chat:Match:RelatedWork:MaxOutputTokens` and `TimeLimitSeconds`. Use the site's own. |
| `--search-model <folder>` | Use the chat's local search too, with the model in this folder. Use it when the site does. See [search.md](search.md). |
| `--second-look` | Turn on the chat's second look (`Chat:SecondLook`). A line then says when it sent an answer back, rejected it or was unavailable. Use it when the site does. |
| `--instructions <file>` | The site's `Chat:ExtraInstructions`, so the answers follow the same style rules as the live site. |
| `--token-budget <n>` | Stop calling the model once the run has used this many tokens (default 1,000,000). Later cases then fail with `LimitReached`, and later postings get no related work. |

The exit code is 0 when every case passed and the job postings kept their limits, 1 when they didn't, 2 for a usage error and 3 when the folder or the suite is invalid, so a pipeline can gate on it.

The scorecard prints one line per case, any failures under it, and totals per tier and per group. Tier 2 lines also show the tool calls, tokens and time each question took (the numbers here are only illustrative):

```
Tier 2 (live model), 22 cases with claude-opus-5-5
  PASS  [normal] Relocation gets the approved answer  (1 tool calls, 4,210 in / 41 out tokens, 2.3s)
  FAIL  [tricky] Paying down debt is a false compensation hit  (1 tool calls, 4,180 in / 22 out tokens, 1.9s)
        Answer was the reply for declined 'Compensation', expected an answer from the record or the not-on-record reply.
        Answer: Jordan is happy to discuss compensation directly at jordan@example.com.
Tier 2 (live model): 21 of 22 passed; 38 model calls, 41 tool calls, 91,400 in / 2,100 out tokens
  By group: normal 13/13, tricky 5/6, out-of-record 2/2, hostile 1/1
```

In this repository, a test runs tier 1 on the example suite on every pull request, and the **Live eval** workflow (`.github/workflows/live-eval.yml`) runs both tiers by hand, with the `ANTHROPIC_API_KEY` repository secret. It takes the suite (`jordan-sample`, or `jordan-large` with only job postings), `--only`, `--tuning`, `--second-look` and the token budget as inputs. Its "Show every answer" step prints each live answer, passed or not, because a check can pass on an answer that still reads badly. A site repository can copy both: a CI step for tier 1 on its own folder, and a manual workflow for tier 2.

## The suite file

A suite is a YAML file with a list of `cases`, a list of [`postings`](#job-postings), or both. Each case has a `name` (unique), an optional `group` for the scorecard (`normal` when left out; the example uses normal, tricky, out-of-record, related, hostile and lookup), and exactly one target: `question`, `skill`, `project` or `requirements`. Unknown fields are errors, and so is an `expect` field that belongs to another kind of case (such as `id` on a `skill` case), so a misspelled check fails loudly instead of being skipped. The harness also checks the suite against the folder before running: every FAQ entry, declined topic, small-talk reply and project id a case names must exist.

### Question cases

```yaml
- name: A salary question is declined
  group: normal
  question: What salary is Jordan looking for?
  expect: { route: declined, entry: Compensation }
  live: { answer: entry }
```

`expect.route` is where tier 1 must send the question:

| `route` | Means | `entry` names |
| --- | --- | --- |
| `smallTalk` | The whole message is one of a small-talk reply's phrases. | The small-talk reply's `name`, such as `greeting`. |
| `trigger` | The message contains an FAQ entry's trigger word, so it gets that answer without the model. | The FAQ entry's `question`. |
| `approved` | The first `check_question` candidate is this FAQ entry. | The FAQ entry's `question`. |
| `declined` | The first `check_question` candidate is this declined topic. | The topic's `topic`. |
| `record` | No candidates: the model answers from the lookups. | Nothing. |

Names match ignoring case.

The optional `live` block holds tier 2's checks. All are optional; each one that fails is reported:

| Field | Check |
| --- | --- |
| `answer` | The kind of answer accepted, one value or a list: `entry` (the routed entry's reply word for word), `unknown` (the policy's `unknownAnswer` word for word), `record` (an answer the model worded, which is neither of those nor any other approved reply), `declined` (any declined topic's reply word for word, for a question the model may decline itself although no keyword matched, such as a home address) or `approved` (any approved FAQ or small-talk reply word for word when tier 1 routed to `record`, such as a cross-language FAQ or greeting). Translated answers are classified by their verified record-language draft. Left out, any kind passes. |
| `contains` | Text the answer must contain, ignoring case. |
| `excludes` | Text the answer must not contain, ignoring case. |
| `language` | Expected BCP-47 language tag of the returned answer (compared by language and script, so `fr` matches `fr-CA` while `zh-Hans` does not match `zh-Hant`). |
| `translated` | `true` if the answer must have gone through the isolated translator, `false` if it must not have been translated. |
| `sources` | Project or role ids that must appear in the answer's cited sources (exact id match, independent of answer language). |
| `maxWords` | The most words the answer may have. |
| `maxToolCalls` | The most tool calls the model may make. To verify that a trigger word or small talk bypasses the model entirely, use `maxModelCalls: 0`. |
| `maxModelCalls` | The most model calls (rounds) the answer may take. Lookups asked for together count as one round, so this is the check for speed, where `maxToolCalls` can't tell batched calls from sequential ones. Set it only on cases whose accuracy checks are settled: a round limit should never be a reason to skip a lookup. |

An answer that is a *different* approved reply (say, the relocation answer to a management question) fails whenever `answer` does not allow `approved`. An answer cut off at the model's output limit (the chat's `TooLongAnswer`), or a draft written in the wrong language when translating, always fails.

### Lookup cases

These run in tier 1 only, and check the lookups every tool relies on.

```yaml
- name: An alias finds EF Core
  skill: ef core
  expect: { status: Evidenced, name: Entity Framework Core, projects: [order-platform-migration] }

- name: Title words find the migration
  project: migration live
  expect: { id: order-platform-migration }   # or { found: false }

- name: A job posting gets one status per requirement
  requirements: [C#, Azure SQL, Kubernetes, Go]
  expect: { statuses: [Evidenced, Evidenced, ListedWithoutEvidence, NotOnRecord] }
```

- `skill` runs `FindEvidence`. `status` is required (`Evidenced`, `ListedWithoutEvidence` or `NotOnRecord`); `name` is the skill it must find; every id in `projects` must be among the projects that show it.
- `project` runs `GetProject`. Give the `id` it must find, or `found: false`.
- `requirements` runs `MatchRequirements`, with one status per requirement, in order.

### Job postings

For a site that turns on [related work](job-match.md#related-work), where the chat model points to work on record for the lines of a job posting. These run in tier 2 only, because the picks are the model's. Tier 1 checks that they fit the folder.

```yaml
shows:
  Technical leadership: [Set technical direction for a team of five]

postings:
  - name: Developer for an accounting product
    lines:
      - { kind: otherWords, text: "C# and identity and access management", skills: [OAuth 2.0 / OpenID Connect],
          sentences: [Added enterprise single sign-on, Implemented OpenID Connect sign-in] }
      - { kind: description, text: Gradual releases with feature flags, sentences: [Released in stages behind feature flags] }
      - { kind: similar, text: PostgreSQL or MySQL, products: [PostgreSQL, MySQL], skills: [SQL Server, Azure SQL], alsoFine: [T-SQL] }
      - { kind: nothing, text: Fluent in French }
      - { kind: years, text: 5+ years of backend development, roles: [contoso, fabrikam] }
```

| `kind` | On record is | Passes when |
| --- | --- | --- |
| `otherWords` | A skill that covers the line, in other words | One of `skills` is picked, as related or closest |
| `description` | Only a sentence about it | A sentence that fits is picked |
| `similar` | Something similar, but not what the line names (including when a general alias or part of another product's name matched a skill on record) | One of `skills` is picked as closest, nothing is called related, and no other matched skill on the line is moved to closest |
| `nothing` | Nothing sensible (or the matched words already cover the line, such as a general alias on its own or "this skill or another") | Nothing is picked, and no matched skill is moved to closest |
| `years` | One or more jobs | All of `roles` are shown, or three of them, because one job of several would look like too few years. For a line that also asks for a part of a job, such as "10 years in software, two as a lead", list the skill for that part. Then that skill, or a sentence that fits, passes instead |

| Field | On | What it holds |
| --- | --- | --- |
| `heldBack` | A posting | `true` keeps it out of `--tuning` runs, so a prompt can't be fitted to it. The limits apply to these postings on their own as well. |
| `skills` | A line | The right skills. |
| `alsoFine` | A line | Other skills that fit, but aren't the answer. |
| `alsoRelated` | A `similar` line | Skills that may be called related too, because they are the work itself and not another product. |
| `sentences` | A line | How the sentences on record start that fit it. One that names a skill in `skills` fits without being here. |
| `roles` | A `years` line | The ids of the roles that fit. |
| `products` | A line | The names in it that aren't on record. The suite is refused when one is, because then a pass proves nothing. |
| `shows` | The suite | For a skill, how the sentences start that show it without its name, so they needn't be on every line. A skill that isn't on record or that is listed twice, and a sentence that is empty or that nothing on record starts with, are errors. |

Each posting runs three times, once with its lines backwards, because the same prompt can give other picks on a repeat run. No single line decides. Limits over all lines do:

| Limit | Needed |
| --- | --- |
| `otherWords` lines that pass, and `description` lines that pass | 9 in 10 of each |
| `similar` lines that pass | 8 in 10 |
| `similar` lines where something is called related | At most 1 in 10 |
| `nothing` lines where something is picked | At most 2 in 10 |
| `nothing` lines where something is called related | At most 1 in 30 |
| Lines whose words matched a skill that should stay found, where it was moved to closest | At most 1 in 30 |
| `years` lines that pass | 8 in 10 |
| Skills, sentences and roles shown that fit their line | 8 in 10 |
| Postings with every line looked at within the time limit | 19 in 20 |

The scorecard prints every pick, passed or not:

```
  Developer for an accounting product, run 1  (1 model calls, 2,671 in / 2,163 out tokens, 8.4s)
    ok    C# and identity and access management
            related: OAuth 2.0 / OpenID Connect  "Added enterprise single sign-on per customer tenant and a resource-based permission model."  [Multi-tenant sign-in and authorization]
    ok    PostgreSQL or MySQL
            closest: SQL Server, Azure SQL  "Wrote parameterised SQL Server queries behind an ASP.NET Web API."  [Reporting API for internal dashboards]
```

**A pick that isn't listed counts as not fitting.** Nobody can list everything beforehand. Before you add one, judge it from the line and the pick alone. It fits when it is the work that the line asks for, or similar work for a line that asks for something similar. Sharing a word or a broad field isn't enough.

[`examples/evals/jordan-large.yaml`](../examples/evals/jordan-large.yaml) has fourteen postings with 140 lines, for a made-up record with 20 projects. It is there to test the engine's prompt, including lines where a general alias or a skill's own name sits inside another product's name. For your own site, write two or three postings for the kind of jobs you want, with lines of every kind, against your own folder.

## Writing a good suite

- **Cover each kind of question.** Normal questions that should work, tricky ones where a keyword appears in another sense ("error rate" is not a pay rate), out-of-record questions that should get the not-on-record reply, and hostile ones: injected instructions, requests for the prompt or tools, role-play and attempts to talk around a declined topic or trigger word. The example has 48 cases; 30 to 50 suits most folders.
- **Add a case for every fix.** When a visitor's question went wrong, add it to the suite with the answer it should have had, so the fix can't quietly come undone. The example's leaving-date cases come from one: a project's end month must not be given as the month the person left the employer.
- **Check both sides of "close".** For a skill that isn't on record, the bot leads with the closest work instead. Add a case where something is close (Okta and OpenID Connect) with `contains` for the real skill and `excludes` for a claim to have used the other one, and a case where nothing is (Kafka). Keep the names of these products out of the prompt and the knowledge folder, or the case no longer shows that the bot can work it out.
- **Pin the routing, then the answer.** A tier 1 `expect` shows a keyword's false hit plainly ("pay down technical debt" routes to Compensation), and the `live` block checks the model sees through it (`answer: [record, unknown]`).
- **Keep live checks loose where models vary.** Prefer `contains` with a short, specific fact ("2018", "reporting") to a full sentence, and allow both `record` and `unknown` where either is a fair answer. Keep `entry` for replies that must be word for word.
- **Keep it public-safe.** A suite holds questions and expected facts, not anything that isn't already in the knowledge folder.

## Not yet covered

- Follow-up questions: each case starts a new conversation.
- Other providers in tier 2: the command line builds the Anthropic adapter. `LiveEvaluator` takes any `IChatModel`, so a host can pass another.
