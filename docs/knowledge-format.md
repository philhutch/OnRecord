# Knowledge format

A person's knowledge lives in one folder. OnRecord reads only this folder, so anything not in it can never reach a visitor or an AI tool. `examples/jordan-sample/` is a complete, made-up example.

```
profile.yaml        who you are, what you want, how to reach you
experience.yaml     roles (newest first) and education
skills.yaml         skills, other names for them, and the projects that show them
faq.yaml            approved answers to common questions (optional)
policy.yaml         how answers are worded and which topics are declined
projects/*.md       one file per piece of work: front matter, then the story
```

All files are UTF-8. Dates are `YYYY-MM` (year and month), except `profile.lastUpdated`, which is `YYYY-MM-DD`. Unknown fields are rejected, so a typo fails loudly instead of being ignored.

## profile.yaml

| Field | Required | Notes |
| --- | --- | --- |
| `name`, `headline`, `location`, `summary` | yes | Shown as written. |
| `workPreferences.targetRoles` | no | List of role titles. |
| `workPreferences.workSetup`, `workPreferences.availability` | yes | Plain sentences, e.g. "Hybrid in the Seattle area". |
| `contact.email` | yes | The address the assistant points people to. |
| `contact.note` | no | A line shown with the email. |
| `links` | no | `label` and an absolute `url`. |
| `lastUpdated` | yes | Returned with answers so stale facts are visible. |

## experience.yaml

`roles`: each has `id` (referenced by projects), `employer`, `title`, `start`, optional `end` (leave it out for a current role), optional `location`, `summary`, and `projects` (a list of project ids). Every project sits under exactly one role: the one its `role` field names.

`education`: each has `institution`, `credential` and optional `year` (four digits).

## skills.yaml

Each skill has `name`, `category`, optional `aliases` (other names a recruiter might use, such as `ef core`), `evidence` (project ids) and an optional `note`.

`evidence` and the projects' own `skills` lists must agree both ways: a project in a skill's evidence names that skill, and a skill a project names lists that project. The order of `evidence` doesn't matter, because answers list projects newest first.

A skill with no evidence is allowed. OnRecord reports it as "listed, no project on record" instead of overstating it. Names and aliases must be unique, ignoring case and surrounding spaces, and can't be blank.

Use `note` for caveats a recruiter should hear with the skill, such as "design work, not day-to-day code" or which services a broad skill covers. Lookups return the note with every match.

## faq.yaml

`faq`: each entry has `question`, `answer` and optional `keywords`. Use it for answers you have approved word for word. When a question matches both an FAQ entry and a declined topic, the FAQ answer is given, since you approved it. A question matches an entry when it contains one of the keywords, or the entry's question without its trailing punctuation, as whole words: `relocate` matches "Would you relocate?" but not "relocated the service". When several entries match, the longest matched keyword wins, then the order in the file. Keywords can still match a word used in another sense, so prefer phrases to single words that also appear in technical questions: `relocate`, not `move`, which would also catch "move the database".

## policy.yaml

| Field | Notes |
| --- | --- |
| `voice` | `third-person` (default) or `first-person`. |
| `unknownAnswer` | What the assistant says when something isn't on record. Point to your email. |
| `declinedTopics` | Each has `topic`, `keywords` and the `response` to give instead. They match the way FAQ keywords do: whole words and phrases, longest match first, then file order (`pay` matches "What's the pay?" but not "payments API"). Prefer phrases to single words that also appear in technical questions: `hourly rate`, not `rate`, which would also catch "error rate". |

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

## How lookups match skills

Requirements and questions are matched against skill names and aliases as whole terms, ignoring case:

- Symbols belong to the term: `C` doesn't match "C#" or "C++", and `js` doesn't match "Node.js". `.NET` matches "ASP.NET", and `C#` matches "C#12".
- A longer name wins over a shorter one inside it: "Azure SQL" matches the Azure SQL skill, not also an `azure` or `sql` alias.
- A broad alias matches any phrase that contains it: `azure` matches "Azure Kubernetes Service". Each match says which words matched and carries the skill's `note`, so the caller can tell that only "Azure" did. Keep broad aliases when people really use them (a plain "Azure" requirement should still find your Azure work), and use `note` to say what they cover.

## What never goes in this folder

Assume everything here will be shown to the public, because a chatbot can be tricked into repeating its context. Leave out: salary figures, family details, names of colleagues or clients, internal ticket or pull request numbers, confidential technical details, and anything you would not print on your website.
