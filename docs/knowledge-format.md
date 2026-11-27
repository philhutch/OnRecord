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

`roles`: each has `id` (referenced by projects), `employer`, `title`, `start`, optional `end` (leave it out for a current role), optional `location`, `summary`, and `projects` (a list of project ids).

`education`: each has `institution`, `credential` and optional `year`.

## skills.yaml

Each skill has `name`, `category`, optional `aliases` (other names a recruiter might use, such as `ef core`), `evidence` (project ids) and an optional `note`.

A skill with no evidence is allowed. OnRecord reports it as "listed, no project on record" instead of overstating it. Names and aliases must be unique, ignoring case.

## faq.yaml

`faq`: each entry has `question`, `answer` and optional `keywords`. Use it for answers you have approved word for word.

## policy.yaml

| Field | Notes |
| --- | --- |
| `voice` | `third-person` (default) or `first-person`. |
| `unknownAnswer` | What the assistant says when something isn't on record. Point to your email. |
| `declinedTopics` | Each has `topic`, `keywords` and the `response` to give instead. |

## projects/*.md

```markdown
---
id: order-platform-migration          # defaults to the file name
title: Live migration of the order platform to Azure SQL
role: contoso                         # a role id from experience.yaml
start: 2023-02                        # optional
end: 2023-08                          # optional
skills: [C#, Azure SQL]               # names from skills.yaml
summary: One or two sentences.
---
## What

The problem and the outcome.

## How

The approach, decisions and trade-offs.
```

## What never goes in this folder

Assume everything here will be shown to the public, because a chatbot can be tricked into repeating its context. Leave out: salary figures, family details, names of colleagues or clients, internal ticket or pull request numbers, confidential technical details, and anything you would not print on your website.
