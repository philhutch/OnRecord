# Knowledge format

A person's knowledge lives in one folder. OnRecord reads only this folder, so anything not in it can never reach a visitor or an AI tool. `examples/jordan-sample/` is a complete, made-up example.

**Everything in the folder can reach the public**, so read [what never goes in it](#what-never-goes-in-this-folder) first. This page is the reference. To write your own folder step by step, follow [Write your knowledge folder](writing-your-knowledge-folder.md).

```
profile.yaml        who you are, what you want, how to reach you
experience.yaml     roles (newest first) and education
skills.yaml         skills, other names for them, and the projects that show them
faq.yaml            approved answers to common questions (optional)
policy.yaml         how answers are worded and which topics are declined
projects/*.md       one file per piece of work: front matter, then the story
```

All files are UTF-8. Dates are `YYYY-MM` (year and month), except `profile.lastUpdated`, which is `YYYY-MM-DD`. Unknown and repeated fields are rejected, so typos and duplicate keys fail loudly instead of being ignored or silently overwritten.

## profile.yaml

| Field | Required | Notes |
| --- | --- | --- |
| `name`, `headline`, `location`, `summary` | yes | Shown as written. |
| `language` | no | BCP-47 language tag the record is written in, such as `en` (default), `fr`, `fr-CA`, `es`, `de`, `ja`, `zh-Hans`, `zh-Hant`, `ar`. Used by the chatbot and MCP server when answering visitors in other languages, and by the static site to mark non-English record content with `lang` (and `dir="rtl"` for right-to-left languages). |
| `workPreferences.targetRoles` | no | List of role titles. |
| `workPreferences.workSetup`, `workPreferences.availability` | yes | Plain sentences, e.g. "Hybrid in the Seattle area". |
| `contact.email` | yes | The address the assistant points people to. |
| `contact.note` | no | A line shown with the email. |
| `links` | no | `label` and an absolute `url`. |
| `lastUpdated` | yes | Returned with answers so stale facts are visible. |
| `highlights` | no | Project ids to feature on the overview, in order. Left out, the overview features the three newest projects. |
| `coreSkills` | no | Skill names (not aliases) to list as core skills on the overview, in order. Left out, it lists the eight skills shown by the most projects, ties in file order, leaving out skills with no project. |
| `photo.path`, `photo.alt` | no | A photo shown next to the name. `path` is relative to the knowledge folder (for example `images/jordan.jpg`), must be a `.jpg`, `.jpeg`, `.png` or `.webp` file in the folder, and can't start with `/` or contain `..`. `alt` is required with a path. The file is published exactly as it is, including any place, date or device stored inside it, so remove those details first. Leave `photo` out for no photo. |

### The overview

The `get_overview` lookup (and MCP tool) gives a quick, fixed overview built only from this folder, with no language model: name, headline, location, work setup, availability, summary, photo, the highlighted projects (id, title, employer, period, summary), core skills, and each role's employer, title and period, newest first. A web front end shows it as the overview card and at the top of the resume page, and chooses which parts to show; it may, for example, leave availability off the card and let the chat give it when asked.

## experience.yaml

`roles`: each has `id` (referenced by projects), `employer`, `title`, `start`, optional `end` (leave it out for a current role), optional `location`, `summary`, and `projects` (a list of project ids). Every project sits under exactly one role: the one its `role` field names.

`education`: each has `institution`, `credential` and optional `year` (four digits).

## skills.yaml

Each skill has `name`, `category`, optional `aliases` (other names for it, such as `ef core`; see [Aliases](#aliases)), optional `matchCase` (names that count in free text only when written like a name with the same letter casing, such as `React` or `REST`), `evidence` (project ids) and an optional `note`.

`evidence` and the projects' own `skills` lists must agree both ways: a project in a skill's evidence names that skill, and a skill a project names lists that project. The order of `evidence` doesn't matter, because answers list projects newest first.

A skill with no evidence is allowed. OnRecord reports it as "listed, no project on record" instead of overstating it. Names, aliases and `matchCase` entries must be unique across skills, ignoring case and surrounding spaces, and can't be blank. A skill's own `name` may appear in its `matchCase` list to require case-sensitive matching for that name; don't put the same alias in both `aliases` and `matchCase`.

Use `note` for caveats a recruiter should hear with the skill, such as "design work, not day-to-day code" or which services a broad skill covers. Lookups return the note with every match.

### Aliases

An alias is another name for the same thing, such as `oidc` for OpenID Connect. A match on it counts as a match on the skill itself, for the chatbot, for AI tools and for a [job posting](job-match.md). So leave out what is only close:

- **Another product, language or practice** becomes a skill of its own when a project shows it. The example person has T-SQL next to SQL Server, and .NET next to C#. When no project shows it, leave it out: the chatbot looks for the closest skill by itself.
- **A broader name** matches the other products under it too. `entity framework` would count Entity Framework 6 as Entity Framework Core, so the example person has only `ef core`.
- **An ordinary word** also matches where nobody means the skill — and a skill's own `name` can be an ordinary word too. "Authorization" matches "Valid work authorization", "React" matches "ability to react quickly", and `rest` matches "the rest of the team". Where a longer name works (such as "Resource-based authorization" instead of "Authorization"), use it. Where people use the short word itself (`React`, `REST`, `Go`), list it under `matchCase` instead of `aliases` (or list the skill's own `name` under `matchCase`):

```yaml
  - name: React
    category: Frameworks
    aliases: [react.js]
    matchCase: [React]
    evidence: [storefront-redesign]
  - name: REST APIs
    category: Architecture
    aliases: [rest api, restful]
    matchCase: [REST]
    evidence: [reporting-api]
```

In a job posting or `match_requirements` call, a `matchCase` name counts only when written with the exact same letter casing: `REST` matches "SOAP and REST" and "REST, GraphQL or gRPC", not "the rest of the team" or "Rest of the team", and `Authorization` doesn't match "Valid work authorization". Matching checks only letter casing (no language-specific sentence rules), so a sentence-case word capitalized at the start of a sentence still matches; prefer a longer skill name where one fits. Direct lookups (`find_evidence`) and chat questions ("what react work has Jordan done?") still ignore case; in chat that can occasionally trigger an extra search hint on an ordinary word (such as "the rest of Jordan's career"), which is only a lookup hint and never evidence.

## faq.yaml

`faq`: each entry has `question`, `answer` and optional `keywords`. Use it for answers you have approved word for word. Keywords find candidates, and the assistant checks that a candidate fits what was asked before giving its answer. When a question fits both an FAQ entry and a declined topic, the FAQ answer is given, since you approved it. A question matches an entry when it contains one of the keywords, or the entry's question without its trailing punctuation, as whole words: `relocate` matches "Would you relocate?" but not "relocated the service". When several entries match, the one with the longest matched keyword comes first, then the order in the file. A keyword used in another sense (`move` in "move the database") only adds a candidate the assistant rejects, so favour catching the questions you mean over avoiding every such word, but prefer `relocate` to `move` where a phrase does the job.

An entry can also have `triggers`: words or phrases that always get its answer, whatever else the message asks. A message that contains a trigger, as a whole word or phrase the same way keywords match, gets that answer word for word without the model, like small talk (and ahead of it, if a message is both), and `check_question` returns it as the only candidate, marked `triggered`, so MCP clients give it without checking the fit. Use triggers for a name that only ever means one thing to your visitors, such as a club with its own site; a trigger never gives way to a better-fitting answer, so don't use one for a word that might be part of a real question. `ramblers` matches "Is Jordan relocating for the Ramblers?" but not "rambler". When a message contains triggers from more than one entry, the longest trigger wins, then the order in the file. A trigger can belong to only one entry, ignoring case.

```yaml
faq:
  - question: Anything about the Ramblers
    answer: Jordan's hiking club, the Ramblers, has its own site at https://example.com/ramblers.
    triggers: [ramblers]
```

## policy.yaml

| Field | Notes |
| --- | --- |
| `voice` | `third-person` (default) or `first-person`. |
| `unknownAnswer` | What the assistant says when something isn't on record. Point to your email. |
| `smallTalk` | Optional approved replies to greetings, thanks and goodbyes. Each has a `name`, `phrases` and the `reply`. See below. |
| `declinedTopics` | Each has `topic`, `keywords` and the `response` to give instead. They match the way FAQ keywords do: whole words and phrases, as candidates the assistant confirms, after any FAQ candidates (`pay` matches "What's the pay?" but not "payments API"). Prefer phrases to single words that mostly appear in technical questions: `hourly rate`, not `rate`, which would also catch "error rate". |

### Small talk

A chat that checks every answer against the record would otherwise answer "hi" with the "not on record" reply. A message gets a small-talk `reply` only when the whole message is one of its `phrases`, ignoring case, punctuation and spacing: "Hi!", " hi " and "HI :)" all match `hi`, but "Hi, has Jordan used Azure?" doesn't, and goes to the model as a question. Punctuation between words counts as a space, so "bye-bye" matches `bye bye`, but apostrophes are dropped, so `that's all` and `thats all` match the same messages. The reply is given word for word, never sent to the model, and still logged with the conversation. A greeting in another language does go to the model: it translates the message, looks it up, gets the same reply for it, and the visitor sees that reply translated. A phrase can belong to only one reply, and needs at least one letter or digit.

```yaml
smallTalk:
  - name: greeting
    phrases: [hi, hello, hey, good morning]
    reply: Hi! Ask me anything about Jordan's experience, or tap a question below.
```

## projects/*.md

```markdown
---
id: order-platform-migration          # defaults to the file name
title: Live migration of the order platform to Azure SQL
role: contoso                         # a role id from experience.yaml
start: 2023-02                        # optional
end: 2023-08                          # optional, needs start
skills: [C#, Azure SQL]               # names from skills.yaml
summary: One or two sentences.
---
## What

The problem and the outcome.

## How

The approach, decisions and trade-offs.
```

A project's `start` and `end` are the months the person worked on that project, which can end well before the role does. The chatbot and MCP instructions say so, and take the dates someone joined or left an employer only from the roles in `experience.yaml`: leaving is the end of the last role at that employer, since an earlier role can end in a promotion; `get_project` returns that role, with its period, next to the project. So project text can say "before Jordan left" without a month: keep the leaving date in the role, in one place.

## How lookups match skills

Requirements and questions are matched against skill names and aliases as whole terms, ignoring case:

- Symbols belong to the term: `C` doesn't match "C#" or "C++", and `js` doesn't match "Node.js". `.NET` matches "ASP.NET", and `C#` matches "C#12".
- A longer name wins over a shorter one inside it: "Azure SQL" matches the Azure SQL skill, not also an `azure` or `sql` alias.
- Each matched skill has its own status, because one requirement can name a skill that a project shows and one that none does. "Azure SQL on Kubernetes" is `Evidenced` as a whole, through Azure SQL, while Kubernetes in it is `ListedWithoutEvidence`.
- A broad alias matches any phrase that contains it: `azure` matches "Azure Kubernetes Service". Each match says which words matched and carries the skill's `note`, so the caller can tell that only "Azure" did. Keep broad aliases when people really use them (a plain "Azure" requirement should still find your Azure work), and use `note` to say what they cover.
- Names listed in a skill's `matchCase` field match in postings and requirements only with the exact same letter casing, while `find_evidence` and chat questions still ignore case.

## What never goes in this folder

Assume everything here will be shown to the public, because a chatbot can be tricked into repeating its context. Leave out: salary figures, family details, names of colleagues or clients, internal ticket or pull request numbers, confidential technical details, and anything you would not print on your website. [Privacy first](writing-your-knowledge-folder.md#1-privacy-first) has the full list and what is easy to miss.
