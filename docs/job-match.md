# Job match design

A visitor pastes a whole job posting and sees what is on record for each requirement. This page is the plan. Nothing here is built yet.

Tracking issue: [#33](https://github.com/philhutch/OnRecord/issues/33). Where it fits in the visitor's journey: [web-front-end.md](web-front-end.md). Written with the made-up example person.

![The paste box, then the result: requirements with the matching words highlighted and the projects that show them, one listed skill with no project, and three lines with no match](design/job-match/wide.png)

![On a phone: a posting pasted into the chat by mistake opens in the paste box, then the result in the light and dark themes](design/job-match/phone.png)

The pages behind the pictures are in [`design/job-match/`](design/job-match/): [`paste.html`](design/job-match/paste.html) and [`result.html`](design/job-match/result.html), for the posting in [`posting.txt`](design/job-match/posting.txt).

## The rule that shapes it

**Show what matched. Never say a requirement is met.**

A match is a word in the posting that is also a skill on record. That is a fact. Whether the person meets the requirement is a judgement, and a wrong one costs trust in either direction.

Trying the current matcher on whole lines shows why:

| Line in a posting | On record | Trap |
| --- | --- | --- |
| C#, Kafka and Terraform | C# | The line counts as evidenced on C# alone |
| Azure Kubernetes Service | Azure | A broad name matches part of a more specific one |
| 5+ years building web applications | Nothing by that name | A plain "not on record" is wrong for someone with ten years |
| Work with the rest of the team | REST, if the folder has `rest` as an alias | An ordinary word matches a skill |

So the result shows the posting's own line with only the matching words highlighted. The visitor sees at once that Kafka and Terraform are not marked, without the engine having to know what they are.

## What the visitor sees

1. **Open.** The "Match Jordan Sample to my job posting" chip swaps the ask box for a paste box. "Back to chat" returns with nothing lost.
2. **Or paste into the chat.** Today a long paste is cut at 1,000 characters without a word. Instead, the whole text opens in the paste box, with a line that says why.
3. **Result.** It appears in the chat, so it is saved, copied and cleared with it. Required lines come before nice-to-have ones.

| Group | What is in it | What each line shows |
| --- | --- | --- |
| Found on record | Lines with at least one skill that a project shows | Highlighted words, the best projects linked to the resume, "and 3 more", and the skill's own note |
| Listed, with no project to show it | Lines whose only matches are skills without a project | Highlighted words and the note |
| No match found | Every other requirement line | "Ask about this" |

   When a line matches several skills, each one keeps its own evidence. A project that shows only some of them names which: "Reporting API for internal dashboards (SQL Server)". A skill with no project says so under the line: "Kubernetes: listed, with no project to show it."
4. **Ask about this** sends that one line to the chat as a normal question, for example: `The posting asks for "Kafka or another message broker". Does Jordan Sample have that?` The chat's evidence rules and limits apply. This is where years, soft skills and different wording get a proper answer. Lines over 300 characters don't get the button.
5. **Next steps.** Chips for the project that came up most, contacting the person, and matching another posting. "Contact" is an email link until the contact form ([#17](https://github.com/philhutch/OnRecord/issues/17)) exists.

Other cases:

| Case | What happens |
| --- | --- |
| No requirements recognised | "I couldn't find any requirements in that. Try pasting just the list of what they're looking for." The text stays in the box |
| Only a link | "Please paste the posting's text. I can't open links." |
| Over 8,000 characters | The counter says how far over it is, and "Match posting" waits. Nothing is cut |
| Limit reached, or the server is down | The usual message. The text stays in the box |
| The model is down or its budget is spent | Job match still works, because it uses no model |

## Reading a posting

No model. A reader in Application sorts lines with short fixed lists. Paragraphs are split into sentences first.

1. **Headings.** A line is a heading only when the whole line is a known phrase, such as "What you'll bring", "Qualifications" or "Nice to have". "Strong SQL skills" is a requirement, not a heading.
2. **With a requirements heading,** the lines under it and under nice-to-have headings are the requirements. Everything else is skipped: company, duties, benefits, pay, how to apply. A short line the reader doesn't know, sitting right above a list, ends the section.
3. **Without one,** every bullet counts, except under a duties, benefits or company heading. So does a sentence with a requirement word, such as "experience", "must have", "years" or "an asset".
4. **Just a list.** With no known heading and no bullets, when every line is short, every line counts. This covers a visitor who pastes only the skills: "C#", "Kafka" and "Terraform" give three rows, and the two that aren't on record appear under "No match found".
5. **Skipped lines** are counted at the end and can be opened, so nothing disappears silently.

A rough version of these rules, tried on nine made-up postings, picked out all 56 requirement lines and no others. Four are laid out like full real postings, and five are short lists with and without bullets or headings. They were written by the same author as the rules, so the build adds more, including awkward ones and an unknown heading.

English only at first. Another language needs its own word lists.

## How it works

`POST /match`, in the chat API:

```json
{ "posting": "...", "conversationId": "..." }
```

```json
{
  "conversationId": "...",
  "outcome": "Matched",
  "requirements": [
    {
      "text": "Azure SQL or SQL Server, including schema changes on live systems",
      "niceToHave": false,
      "matches": [
        { "start": 0, "length": 9, "skill": "Azure SQL", "status": "Evidenced", "note": null },
        { "start": 13, "length": 10, "skill": "SQL Server", "status": "Evidenced", "note": null }
      ],
      "sources": [
        { "kind": "project", "title": "Live migration of the order platform to Azure SQL", "anchor": "project-order-platform-migration", "skills": ["Azure SQL"] },
        { "kind": "project", "title": "Reporting API for internal dashboards", "anchor": "project-reporting-api", "skills": ["SQL Server"] }
      ],
      "moreProjects": null
    }
  ],
  "skipped": ["Four weeks of vacation"]
}
```

- **`MatchJobPosting`** in Application reads the posting, then uses the same matching as `match_requirements`, which also gains where each match starts and ends. The MCP tool keeps its answers.
- **Evidence belongs to a skill, not a line.** Each match has its own status, and each source names the matched skills it shows. Projects are ranked as in `match_requirements`, except that one showing a skill not yet covered goes first, so every skill with evidence has a project beside it. That usually means two projects, or more when a line needs them.
- **Limits.** 8,000 characters and 20 postings an hour for each visitor, both settings, counted apart from chat questions. The human check applies as it does to the chat.
- **Log.** One turn in the visitor's conversation, masked and kept like any other. The answer is saved as plain text, so it can go with a contact message.
- **Matching sends nothing to the model.** The chat sends earlier turns back to the model as context, so match turns must be left out of that. In their place goes one line built from the record: which skills matched. Without this, one posting would add up to 8,000 characters of someone else's text to every later question.
- **"Ask about this" is the exception, on purpose.** The visitor sends one line, of at most 300 characters, as their own question. From then on it is an ordinary turn, just as if they had typed it, and stays in the history so that "Tell me more" works. The chat's evidence rules apply to it like any other question.
- **Telemetry** gets counts and timing, never the text.
- **Screen readers.** Most don't announce highlighting, so each line is followed by hidden text: "Matched: C# and .NET." Each "Ask about this" button also names its line.
- **Page.** The script puts posting text in with `textContent`, never as HTML. The result's wording lives in a `<template>` in `index.html`, so a site can rewrite it.

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| Highlight matching words | True for every line, even one the engine only half understands | A tick or cross for each line, or a score out of 100. Both claim more than the lookup knows |
| No model reads the posting | Free, instant, the same every time, works when the chat is down, and a pasted posting can't carry instructions to a model | A model that splits lines into single skills. Neater rows, but it costs tokens and can drop or reword a requirement. The reader sits in its own class, so this can be added later if real postings need it |
| Gaps are shown, each with "Ask about this" | A visitor who finds a hidden gap stops trusting the rest, and many "gaps" are only wording | Leaving them out, or folding them behind a count |
| The result is part of the chat | Follow-up questions, saving, copying and "New chat" already work there | A page of its own. Easier to link to, but a second place to build and style |
| Matching runs on the server | One matcher, shared with the MCP server and tested once. The owner can see which roles bring visitors | In the browser. The posting would never leave the device, but the matcher would exist twice and could drift |
| Years aren't compared | Dates of projects aren't years with a skill | Adding up project dates, which overlap and have gaps |

## Build steps

1. **Engine and API.** The reader, `MatchJobPosting`, `POST /match`, limits, log and history rule. Tests with the example person and a set of made-up postings in `examples/postings/`.
2. **Page.** Paste box, long-paste handling, result, "Copy chat" and saved chats. Updates the [design guide](design.md) with the highlight and the result rows.
3. **Release.** Each site then picks it up with its version bump and its own wording.

A knowledge folder may need a small fix first: an alias that is also an ordinary word, such as `rest`, should be replaced by `rest api` and `restful`. The [format guide](knowledge-format.md) will say so.

## Done when

- Each made-up posting gives exactly the expected requirement lines, matches and skipped lines.
- No text in the result says or implies that a requirement is met.
- A line with one evidenced skill and one listed skill, such as "C# and Kubernetes", never shows a project as evidence for both.
- A bare list works with bullets, without them, and on one line, and keeps the skills that aren't on record.
- Tests with a unique phrase in the posting show that it never appears in a model call after a match. After "Ask about this", only the chosen line does.
- The result works at 390 px, by keyboard, in both themes and in contrast themes. With a screen reader, a listener can tell which words of "C#, Kafka and Terraform" matched.
