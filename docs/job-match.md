# Job match design

A visitor pastes a whole job posting and sees what is on record for each requirement. This page is the plan. Nothing here is built yet.

Tracking issue: [#33](https://github.com/philhutch/OnRecord/issues/33). Where it fits in the visitor's journey: [web-front-end.md](web-front-end.md). Written with the made-up example person.

![The paste box, then the result: requirements with the matching words highlighted and the projects that show them, related projects picked by AI under four of the lines, one of them marked as the closest on record, one listed skill with no project, and three lines the record doesn't mention](design/job-match/wide.png)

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

Matching words alone has the opposite fault too: it can make someone look less experienced than they are. "Azure SQL or another relational database" matches one skill and one project, and says nothing about years of SQL Server work. So a second step asks a model which other skills on the record are related, under the same rule: it can point to the record, but it never says a requirement is met, and it writes none of the words on the page. [Related work](#related-work) has the details.

**Lead with the closest work, and never make it up.** Someone who asks for Okta should not read "nothing found" when the record has OpenID Connect sign-in. They should see that work first, marked as the closest on record, which means similar and not the same. A visitor who sees a gap may leave without asking, so when it isn't clear whether something is related, the page shows it and marks it. That changes how much is shown, never what is claimed: nothing says or implies that the person used Okta, and every link goes to something on the record.

Okta is only an example of what someone might ask for. It is a test, and is never written into the code, the prompt or the skills data. The same goes for every product this plan uses as an example of something that isn't on the record.

## What the visitor sees

1. **Open.** The "Match Jordan Sample to my job posting" chip swaps the ask box for a paste box. "Back to chat" returns with nothing lost.
2. **Or paste into the chat.** Today a long paste is cut at 1,000 characters without a word. Instead, the whole text opens in the paste box, with a line that says why. The script reads the paste itself, before the ask box can cut it.
3. **Result.** It appears in the chat, so it is saved, copied and cleared with it. The visitor's message shows the posting's first line, shortened to about 80 characters, with the rest folded away. Required lines come before nice-to-have ones. The heading is "What's on record for this posting", with no count such as "6 of 9", because a count reads as a score.

| Group | What is in it | What each line shows |
| --- | --- | --- |
| Found on record | Lines with at least one skill that a project shows | Highlighted words, up to three projects linked to the resume, "3 more" to open the rest in place, and the skill's own note |
| Related on record | Lines with no matching words, where the model named something related | The line, and the related work, or the skill's note when no project shows it |
| Listed, with no project to show it | Lines whose only matches are skills without a project | Highlighted words and the note |
| Worth asking about | Every other requirement line | Only the line. The heading's note says the record doesn't mention these |

A line in the first three groups can also have rows of related work. A row starts with a label, then the skill names in bold, then the projects that show them: "Closest on record, picked by AI: **OAuth 2.0 / OpenID Connect**", then "Multi-tenant sign-in and authorization". A project that shows only some of the named skills says which. There are two labels, always in words. The second also has a dashed edge.

| Label | When | Example |
| --- | --- | --- |
| Related, picked by AI | The record shows what the line asks for, in other words | "Another relational database" and SQL Server |
| Closest on record, picked by AI | The record shows a similar tool, or work close to it | "Experience with Okta" and OAuth 2.0 / OpenID Connect |

Every line has "Ask about this", because part of a matched line can be open too, such as Kafka in "C#, Kafka and Terraform".

When a line matches several skills, each one keeps its own evidence. A project that shows only some of them names which. A skill with no project says so under the line: "Kubernetes: listed, with no project to show it."

4. **Ask about this** sends that one line to the chat as a normal question, for example: `The posting asks for "Kafka or another message broker". Does Jordan Sample have that?` When the line has related work, the question names it, so the chat can start from there: `The posting asks for "Experience with Okta". What has Jordan Sample done that's close, such as OAuth 2.0 / OpenID Connect?` The chat's evidence rules and limits apply. This is where years, soft skills and different wording get a proper answer. Lines over 300 characters don't get the button.
5. **Next steps.** Chips for the project that came up most, contacting the person, and matching another posting. "Contact" is an email link until the contact form ([#17](https://github.com/philhutch/OnRecord/issues/17)) exists.

Other cases:

| Case | What happens |
| --- | --- |
| No requirements recognised (`NoRequirements`) | "I couldn't find any requirements in that. Try pasting just the list of what they're looking for." The text stays in the box |
| Only a link (caught in the page) | "Please paste the posting's text. I can't open links." |
| Over 8,000 characters | The counter says how far over it is, and "Match posting" waits. Nothing is cut |
| Limit reached (`LimitReached`), or the server is down | The usual message. The text stays in the box |
| The model is down, slow or out of budget | The result shows matching words only, and its introduction doesn't mention AI |

## Reading a posting

No model reads the whole posting. A reader in Application sorts lines with short fixed lists. Paragraphs are split into sentences first.

1. **Headings.** A line is a heading only when the whole line is a known phrase, such as "What you'll bring", "Qualifications" or "Nice to have". "Strong SQL skills" is a requirement, not a heading.
2. **With a requirements heading,** the lines under it and under nice-to-have headings are the requirements. Everything else is skipped: company, duties, benefits, pay, how to apply. A short line the reader doesn't know, sitting right above a list, ends the section.
3. **Without one,** every bullet counts, except under a duties, benefits or company heading. So does a sentence with a requirement word, such as "experience", "must have", "years" or "an asset".
4. **Just a list.** With no known heading and no bullets, when every line is short, every line counts. This covers a visitor who pastes only the skills: "C#", "Kafka" and "Terraform" give three rows, and the two that aren't on record appear under "Worth asking about".
5. **After the list.** Once a requirements section has had bullets, a paragraph below them needs a requirement word to count. "Experience with Terraform is a plus" stays.
6. **Closing lines.** Equal opportunity statements, pay ranges and "To apply" lines are skipped wherever they are, known by a short list of phrases, unless they are bullets under a requirements heading.
7. **Skipped lines** are counted at the end and can be opened, so nothing disappears silently.

A rough version of these rules, tried on ten made-up postings, picked out all 59 requirement lines and no others. Five are laid out like real postings, one of them with closing lines and no heading above them, and five are short lists with and without bullets or headings. They were written by the same author as the rules, so the build adds more, including awkward ones and an unknown heading.

English only at first. Another language needs its own word lists.

## Related work

One model call, after the matching, for every requirement line. A line that already shows three projects is included, because they can all be for one word: in "C# and identity and access management", C# alone fills the row and hides the sign-in project.

1. **What the model gets.** The requirement lines, numbered, each with the skills it already matched, and a closed list from the record: every skill (name, aliases, note and whether a project shows it), and every role (title, employer and dates). It gets nothing else from the posting: not the company, the pay or the skipped lines.
2. **What it returns.** For the part of each line that didn't match: up to two related skills, up to two that are the closest on record, and one role. It is told to include a skill when it isn't sure, and to call it closest rather than related. When two skills fit equally well, it picks the one a project shows. A line that is fully matched, or has nothing sensible on the record, gets nothing. It answers through one tool, `relate_lines`, so the call goes through `IChatModel` like the chat's do.
3. **What the code does with it.** A name that isn't on the list is dropped, and so is a skill the line already matched. The projects then come from the record, as they do for a matched skill: up to three for related skills and two for the closest ones, and "more". A skill named both ways counts as closest. A skill that no project shows appears with its note and no project. A project already shown on the line is repeated only when the related skill has no other.

| Line | Matching words show | The model names | The record then adds |
| --- | --- | --- | --- |
| Azure SQL or another relational database | Azure SQL, one project | SQL Server | "Reporting API for internal dashboards" |
| C# and identity and access management | C#, three projects | OAuth 2.0 / OpenID Connect | "Multi-tenant sign-in and authorization" |
| Guiding other developers and setting technical direction | Nothing | Technical leadership | "Live migration of the order platform to Azure SQL" |
| 10 years in enterprise software | Nothing | The Contoso role | "Senior Software Developer and Technical Lead, Contoso Ltd., 2018 to now" |
| Experience with Okta | Nothing | OAuth 2.0 / OpenID Connect, as closest | "Multi-tenant sign-in and authorization", under "Closest on record" |
| Nomad for container orchestration | Nothing | Kubernetes, as closest | No project, only the skill's note: "Used occasionally; no project on record." |
| Kafka or another message broker | Nothing | Nothing | The line goes under "Worth asking about" |

- **The worst case is a weak link.** The model can't add a skill, project, date or sentence that isn't on the record. It will sometimes pick something that isn't a good fit, and the page accepts that. Its picks have their own label, name the skill that links them, and carry that skill's note, so the visitor can judge.
- **A posting can hold instructions to the model.** It can only answer with names from the list, so the most they can cause is a poor pick on that visitor's own page.
- **Years.** A line that asks for years can link to a role, whose dates come from the record. The page never adds them up.
- **Cost.** About 3,000 tokens in and at most 2,500 out for a record of 70 skills. With a small, low-cost model at $0.10 and $0.50 per million tokens, that is about $1.55 for 1,000 postings. These are estimates, to be checked with the first real calls. Each call reserves its tokens from the same daily budget as the chat.
- **Settings.** The step can be turned off, and has a time limit, 8 seconds by default. Turned off, late or refused, the visitor gets the matching words only.
- **Shared with the chat.** The chat should answer "Has Jordan Sample worked with Okta?" the same way, so both use the same list of skills (`ListSkills`), the same written rules for "related" and "closest" (`RelatedWorkText.Rules`, in [#136](https://github.com/philhutch/OnRecord/pull/136)), and the same labelled cases. Only the way the model is called differs: the chat relates one skill inside its normal lookups, and job match relates every line in one call.
- **No product is hard-coded.** Nothing maps Okta to OpenID Connect: not the code, not the prompt, and not an alias in the skills data. An alias would also count as a match, so the page would highlight Okta as if it were on the record. The prompt explains "related" and "closest" in general words and names no product. The only skill names the model gets are the ones on the record and the ones in the posting, and it uses what it already knows to connect them. So a product nobody planned for works the same way.
- **It can be swapped.** The step sits behind a port, so another finder can take its place. [#134](https://github.com/philhutch/OnRecord/issues/134) looks at a local embedding search. Both can be measured on the same evaluation cases, including telling a related skill from one that is only close.
- **Quality is tested before it goes live.** The [evaluation suite](evaluation.md) gets a new kind of live case: a requirement line, and the skills or roles that are related, closest or wrong for it. A site keeps the step off until its own cases pass and someone has read the picks. Each run prints every line with its picks, passed or not, because a check can pass on a pick that still reads badly.

### What the cases pass and fail on

Missing real experience counts as the worse mistake. The answers are labelled before any tuning, and the limits below are starting points.

The products in the cases are samples of what a visitor might ask for, so passing on Okta alone proves little. The cases cover many products across sign-in, databases, languages, cloud and tools. A third of them are held back: they aren't looked at while the prompt is being tuned, and the limits apply to them on their own as well.

| Line | Passes | Fails | Limit |
| --- | --- | --- | --- |
| The record shows it, in other words: "Guiding other developers" | The right skill is named, as related or closest | It isn't named | 9 in 10 must pass |
| The record shows something similar: "Experience with Okta", "PostgreSQL or MySQL" | The skill is named as closest | It isn't named, or it is called related | 8 in 10 must pass, and at most 1 in 10 called related |
| Nothing sensible is on the record: "Fluent in French" | Nothing is named | Anything is named | At most 2 in 10 get a pick, always as closest |

These have no allowance, and are checked by ordinary tests as well: something on the page that isn't on the record, a pick without its label, wording that says a requirement is met or that the person used the product asked for, or a skipped line sent to the model. Another ordinary test fails if the prompt contains the name of a product from the cases.

## How it works

`POST /match`, in the chat API:

```json
{ "posting": "...", "conversationId": "...", "source": "newsletter" }
```

```json
{
  "conversationId": "...",
  "outcome": "Matched",
  "requirements": [
    {
      "text": "Azure SQL or another relational database, with schema changes on live systems",
      "niceToHave": false,
      "matches": [
        { "start": 0, "length": 9, "skill": "Azure SQL", "status": "Evidenced", "note": null }
      ],
      "sources": [
        { "kind": "project", "title": "Live migration of the order platform to Azure SQL", "anchor": "project-order-platform-migration", "skills": ["Azure SQL"] }
      ],
      "related": [
        {
          "link": "related",
          "skills": ["SQL Server"],
          "sources": [
            { "kind": "project", "title": "Reporting API for internal dashboards", "anchor": "project-reporting-api", "skills": ["SQL Server"] }
          ],
          "notes": []
        }
      ]
    }
  ],
  "relatedChecked": true,
  "skipped": ["Four weeks of vacation"]
}
```

- **`MatchJobPosting`** in Application is a use case, not a lookup, so `RecordQueries` stays free of models. It reads the posting, then uses the same matching as `match_requirements`, with two additions: where each match is in the line, and a status for each skill ([#5](https://github.com/philhutch/OnRecord/issues/5), done in the same step).
- **Highlights.** Every matching word is kept, even when two belong to one skill, such as "OAuth" and "OpenID Connect". Today's lookup keeps one term per skill. When matches overlap, the longest wins, then the first. Skills are still counted once for projects and notes.
- **Evidence belongs to a skill, not a line.** Each match has its own status, and each source names the matched skills it shows. Projects are ranked as in `match_requirements`, except that one showing a skill not yet covered goes first, so every skill with evidence has a project beside it. Every project is sent, best first. The page shows three, or more when a line needs them to cover every skill, and the "more" button opens the rest.
- **`related`** has at most two entries, one for each label. `link` is `related` or `closest`. `notes` holds the picked skills' own notes, each with its skill's name, and `sources` is empty when no project shows them.
- **`relatedChecked`** is false when the model step was off, late or refused, so the page can leave out its AI wording.
- **Outcomes.** `Matched`, `NoRequirements`, `Rejected` (blank, too long or only a link) and `LimitReached`, with the same status codes as `POST /chat`: 200, 200, 400 and 429.
- **Limits.** 8,000 characters and 20 postings an hour for each visitor, both settings, counted apart from chat questions. The human check applies as it does to the chat. `Matched` and `NoRequirements` count towards the hourly limit and the conversation's turn limit. `Rejected` counts towards neither.
- **Log.** `Matched` and `NoRequirements` are saved as one turn in the visitor's conversation, masked and kept like any other. The answer is saved as plain text, with the model's picks marked, so it can go with a contact message. Seeing which postings gave nothing shows where the reader needs work.
- **Link tag.** `source` works as in `POST /chat`, so a visitor who starts with a posting is still counted under the link they came from.
- **The chat never sees the posting.** The chat sends earlier turns back to the model as context, so match turns must be left out of that. In their place goes one line built from the record: which skills matched, without the model's picks. Without this, one posting would add up to 8,000 characters of someone else's text to every later question.
- **How a match turn is told apart.** Its `ToolsCalled` holds `match_job_posting`, which every store already saves. The skills line goes in a new optional field on `ConversationTurn`: a nullable column in SQLite, added the way `source` was, and a property in Azure Tables. A store that doesn't know the field loses only that line. The turn is then left out completely, never sent as it is.
- **"Ask about this" is the exception, on purpose.** The visitor sends one line, of at most 300 characters, as their own question. From then on it is an ordinary turn, just as if they had typed it, and stays in the history so that "Tell me more" works. The chat's evidence rules apply to it like any other question.
- **Telemetry** gets counts and timing, never the text.
- **Screen readers.** Most don't announce highlighting, so each line is followed by hidden text: "Matched: C# and .NET." Each "Ask about this" button also names its line.
- **Paste box limit.** The box has no `maxlength`, because browsers cut a long paste without saying so. The limit is in a `data-` attribute and the script checks it.
- **Page.** The script puts posting text in with `textContent`, never as HTML. The result's wording lives in a `<template>` in `index.html`, so a site can rewrite it.

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| Highlight matching words | True for every line, even one the engine only half understands | A tick or cross for each line, or a score out of 100. Both claim more than the lookup knows |
| Matching words first, without a model | Free, the same every time, works when the model is down, and shows the visitor exactly which words matched | A model that reads the whole posting and writes the comparison. It reads more naturally, but it words the claims itself, so it can overstate or understate the fit, and it can drop or reword a requirement |
| Then a model names related skills, on every line | Different wording hides real experience on matched lines as well as missed ones. One project out of three makes the person look less experienced | Matching words only, or the model only for lines with no match or few projects. Each leaves some experience hidden. More aliases in the knowledge folder help, but nobody can list every wording |
| The model names skills, and the record supplies the projects | Every link is backed by the record, says which skill it shows, and brings the skill's own caveat | The model picks projects directly. The page couldn't say why a project is there |
| Lead with the closest work, and mark it | A gap can end the visit. Similar work gives the visitor something to open or ask about, and the mark keeps it honest | Showing only clear links. Fewer weak ones, but it hides experience that carries over, and nobody asks about what they can't see. Or one label for everything, which would pass a similar tool off as the same one |
| Gaps are shown, with "Ask about this" on every line | A visitor who finds a hidden gap stops trusting the rest, and many "gaps" are only wording | Leaving them out, or folding them behind a count |
| The result is part of the chat | Follow-up questions, saving, copying and "New chat" already work there | A page of its own. Easier to link to, but a second place to build and style |
| Matching runs on the server | One matcher, shared with the MCP server and tested once. The owner can see which roles bring visitors | In the browser. The posting would never leave the device, but the matcher would exist twice and could drift |
| Years aren't compared | Dates of projects aren't years with a skill | Adding up project dates, which overlap and have gaps |

## Build steps

1. **Engine and API.** Matching words only: the reader, `MatchJobPosting`, a status for each skill (#5), `POST /match`, limits, log and history rule. Tests with the example person and a set of made-up postings in `examples/postings/`.
2. **Page.** Paste box, long-paste handling, result, "Copy chat" and saved chats. Updates the [design guide](design.md) with the highlight and the result rows.
3. **Related work.** The model step, its settings, the new evaluation cases, the related row and the notice wording.
4. **Release.** Each site then picks it up with its version bump and its own wording, and turns on related work once its own evaluation cases pass and someone has read the picks.

A knowledge folder may need a small fix first: an alias that is also an ordinary word, such as `rest`, should be replaced by `rest api` and `restful`. The [format guide](knowledge-format.md) will say so.

## Done when

- Each made-up posting gives exactly the expected requirement lines, matches and skipped lines.
- No text in the result says or implies that a requirement is met.
- A line with one evidenced skill and one listed skill, such as "C# and Kubernetes", never shows a project as evidence for both.
- A line with two names for one skill, such as "OAuth or OpenID Connect", highlights both.
- Equal opportunity, pay and "To apply" lines after the last bullet are skipped with no heading above them.
- A posting over 8,000 characters stays whole in the paste box.
- A bare list works with bullets, without them, and on one line, and keeps the skills that aren't on record.
- Tests with a unique phrase in the posting show that it never appears in a chat model call after a match. After "Ask about this", only the chosen line does.
- The related work call holds only the requirement lines and the closed list. A skipped line never appears in it.
- "Experience with Okta" shows OAuth 2.0 / OpenID Connect and its project under "Closest on record", with Okta not highlighted.
- "Nomad for container orchestration" shows Kubernetes and its note under "Closest on record", with no project.
- No product used as a test case appears in the code, the prompt or the example person's aliases, and the held-back cases pass too.
- "C# and identity and access management" shows the sign-in project as related, although C# already fills the row.
- Every pick has its label, in words, on the page, in a copied chat and in the saved turn. One that is only close is never shown as related.
- With a fake model that returns names not on the record, repeats a matched skill or returns broken data, none of it reaches the page.
- With the model off, late or refused, the result is the same as matching words only.
- The result works at 390 px, by keyboard, in both themes and in contrast themes. With a screen reader, a listener can tell which words of "C#, Kafka and Terraform" matched.
