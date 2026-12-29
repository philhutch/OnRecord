# Job match design

A visitor pastes a whole job posting and sees what is on record for each requirement. This page is the plan. Nothing here is built yet.

Tracking issue: [#33](https://github.com/philhutch/OnRecord/issues/33). Where it fits in the visitor's journey: [web-front-end.md](web-front-end.md). Written with the made-up example person.

![The paste box, then the result: requirements with the matching words highlighted and the projects that show them, related work picked by AI under seven of the lines, most with a sentence quoted from the record and one marked as the closest on record, one listed skill with no project, and three lines with no match](design/job-match/wide.png)

![On a phone: a posting pasted into the chat by mistake opens in the paste box, then the result in the light and dark themes](design/job-match/phone.png)

The pages behind the pictures are in [`design/job-match/`](design/job-match/): [`paste.html`](design/job-match/paste.html), [`result.html`](design/job-match/result.html) and [`local-search-only.html`](design/job-match/local-search-only.html), for the posting in [`posting.txt`](design/job-match/posting.txt).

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

Matching words alone has the opposite fault too: it can make someone look less experienced than they are. "Azure SQL or another relational database" matches one skill and one project, and says nothing about years of SQL Server work. So a second step uses AI to find what else on the record is related, under the same rule: it can point to the record, but it never says a requirement is met, and it writes none of the words on the page. [Related work](#related-work) has the details.

**Lead with the closest work, and never make it up.** Someone who asks for Okta should not read "nothing found" when the record has OpenID Connect sign-in. They should see that work first, marked as the closest on record, which means similar and not the same. A visitor who sees a gap may leave without asking, so when it isn't clear whether something is related, the page shows it and marks it. That changes how much is shown, never what is claimed: nothing says or implies that the person used Okta, and every link goes to something on the record.

Okta is only an example of what someone might ask for. It is a test, and is never written into the code, the prompt or the skills data. The same goes for every product this plan uses as an example of something that isn't on the record.

## What the visitor sees

1. **Open.** The "Match Jordan Sample to my job posting" chip swaps the ask box for a paste box. "Back to chat" returns with nothing lost.
2. **Or paste into the chat.** Today a long paste is cut at 1,000 characters without a word. Instead, the whole text opens in the paste box, with a line that says why. The script reads the paste itself, before the ask box can cut it.
3. **Result.** It appears in the chat, so it is saved, copied and cleared with it. The visitor's message shows the posting's first line, shortened to about 80 characters, with the rest folded away. Required lines come before nice-to-have ones. The heading is "What's on record for this posting", with no count such as "6 of 9", because a count reads as a score.

| Group | What is in it | What each line shows |
| --- | --- | --- |
| Found on record | Lines with at least one skill that a project shows | Highlighted words, up to three projects linked to the resume, best first, "3 more" to open the rest in place, and the skill's own note |
| Related on record | Lines with no matching words, where AI picked something related | The line, and the related work, or the skill's note when no project shows it |
| Listed, with no project to show it | Lines whose only matches are skills without a project | Highlighted words and the note |
| Worth asking about | Every other requirement line | Only the line. The heading's note says "No match found for these. Ask, and the chat will look further." |

That note is always the same. The page never says that the record doesn't mention something, because the matching words and the AI can both miss it.

The introduction and the second group's heading depend on where the related work came from:

| Picked by | Introduction, after "Highlighted words are on Jordan Sample's record." | Heading |
| --- | --- | --- |
| The chat model | For the rest of each line, AI points to related work, quoted word for word. "Closest on record" means similar, not the same, so ask to see how close it is. | Related on record |
| The local search, [when the chat model can't be used](#when-the-chat-model-cant-be-used) | Where a line has none, AI points to the closest work it found, quoted word for word. That can be similar work, not the same, so ask to see how close it is. | Closest on record |
| Nobody | The rest of a line isn't checked, and neither are years of experience. | No such group |

The notice under the paste box leaves out the AI too when both of its [switches](#why-it-works-this-way) are off.

A line in the first three groups can also have rows of related work. A row starts with a label, then the skill names in bold, then the projects that show them, then one sentence from the record that shows why:

> Closest on record, picked by AI: **OAuth 2.0 / OpenID Connect** · Multi-tenant sign-in and authorization
>
> "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping."

- **The sentence is the record's own,** whole and word for word. It comes from the first project in the row, and starts with "From the first:" when there are others. The resume page shows only a project's summary, so without the sentence a visitor could open the link and not find what it was for.
- **Some work is only in a description.** Then the row has no skill name: "Gradual releases with feature flags" leads straight to the project and its sentence about them.
- **A project that shows only some of the named skills** says which.
- **A role shows its employer,** and its dates when the line asks for years. It never shows the job title, which often covers only the later part of a job.

There are two labels, always in words. The second also has a dashed edge.

| Label | When | Example |
| --- | --- | --- |
| Related, picked by AI | The record shows what the line asks for, in other words | "Another relational database" and SQL Server |
| Closest on record, picked by AI | The record shows a similar tool, or work close to it | "Experience with Okta" and OAuth 2.0 / OpenID Connect |

Every line has "Ask about this", because part of a matched line can be open too, such as Kafka in "C#, Kafka and Terraform".

When a line matches several skills, each one keeps its own evidence. A project that shows only some of them names which. A skill with no project says so under the line: "Kubernetes: listed, with no project to show it."

4. **Ask about this** sends that one line to the chat as a normal question, for example: `The posting asks for "Kafka or another message broker". Does Jordan Sample have that?` When the line has related work, the question names it, so the chat can start from there: `The posting asks for "Experience with Okta". What has Jordan Sample done that's close, such as OAuth 2.0 / OpenID Connect?` When only a sentence was picked, it names the project instead, or the employer when the sentence is about a role. The chat's evidence rules and limits apply. This is where years, soft skills and different wording get a proper answer. Lines over 300 characters don't get the button.
5. **Next steps.** Chips for the project that came up most, contacting the person, and matching another posting. "Contact" is an email link until the contact form ([#17](https://github.com/philhutch/OnRecord/issues/17)) exists.

Other cases:

| Case | What happens |
| --- | --- |
| No requirements recognised (`NoRequirements`) | "I couldn't find any requirements in that. Try pasting just the list of what they're looking for." The text stays in the box |
| Only a link (caught in the page) | "Please paste the posting's text. I can't open links." |
| Over 8,000 characters | The counter says how far over it is, and "Match posting" waits. Nothing is cut |
| More than 60 requirement lines (`Rejected`) | "That's more than 60 requirements. Try pasting the ones that matter most." The text stays in the box |
| Limit reached (`LimitReached`), or the server is down | The usual message. The text stays in the box |
| The chat model is down, slow or out of budget | Matching words, and what the [local search](#when-the-chat-model-cant-be-used) finds on its own |

## Reading a posting

No model reads the whole posting. A reader in Application sorts lines with short fixed lists. Paragraphs are split into sentences first.

1. **Headings.** A line is a heading only when the whole line is a known phrase, such as "What you'll bring", "Qualifications" or "Nice to have". "Strong SQL skills" is a requirement, not a heading.
2. **With a requirements heading,** the lines under it and under nice-to-have headings are the requirements. Everything else is skipped: company, duties, benefits, pay, how to apply. A short line the reader doesn't know, sitting right above a list, ends the section.
3. **Without one,** every bullet counts, except under a duties, benefits or company heading. So does a sentence with a requirement word, such as "experience", "must have", "years" or "an asset".
4. **Just a list.** With no known heading and no bullets, when every line is short, every line counts. This covers a visitor who pastes only the skills: "C#", "Kafka" and "Terraform" give three rows, and the two that aren't on record appear under "Worth asking about".
5. **After the list.** Once a requirements section has had bullets, a paragraph below them needs a requirement word to count. "Experience with Terraform is a plus" stays.
6. **Closing lines.** Equal opportunity statements, pay ranges, contact details and "To apply" lines are skipped wherever they are, known by a short list of phrases or an email address, unless they are bullets under a requirements heading.
7. **Skipped lines** are counted at the end and can be opened, so nothing disappears silently.

A rough version of these rules, tried on ten made-up postings, picked out all 59 requirement lines and no others. Five are laid out like real postings, one of them with closing lines and no heading above them, and five are short lists with and without bullets or headings. They were written by the same author as the rules, so the build adds more, including awkward ones and an unknown heading.

English only at first. Another language needs its own word lists.

## Related work

Two AI models share this step, after the matching:

- **The local search finds.** This is the small model that already runs inside the chat API ([search.md](search.md)). It read the whole record at startup, so comparing a line with all of it is free and takes about 16 ms. It is good at spotting the same thing in other words. It doesn't know what a product is for: asked about Okta, its best find on the example record is the reporting API, with a score too low to show.
- **The chat model decides.** In one call for the whole posting, it says what on the record is related to each line, what is only close, and what isn't worth showing. It knows that Okta and OpenID Connect are for the same job.

Every requirement line goes through both. That includes a line that already shows three projects, because they can all be there for one word: in "C# and identity and access management", they are there for C#.

### What happens to a line

1. **The local search picks up to ten passages** from the record: the five closest in meaning, and the five that share the most words with the line. There is no minimum score, because the chat model decides.
2. **The chat model gets** the requirement lines, numbered, each with the skills it already matched, and a closed list from the record:
   - every skill: name, aliases, note, and whether a project shows it
   - every role: title, employer and dates
   - every project: title
   - numbered sentences that describe those roles and projects: all of them, or those in the passages the search picked. [A trial decides which](#which-sentences-the-chat-model-reads)

   It gets nothing else from the posting. Skipped lines never go to it, and emails and phone numbers are masked, as in the log. But the reader can take a company name in a bare list, or pay among the requirement bullets, for a requirement, and then that line goes too. So the notice under the paste box doesn't promise otherwise.
3. **It returns,** for the part of each line that didn't match:
   - up to two related skills, and up to two that are the closest on record
   - for each of those two kinds, the number of the one sentence that shows it best, which can stand alone without a skill
   - one role, for a line that asks for years

   It is told to include work when it isn't sure, and to call it closest rather than related. When two skills fit equally well, it picks the one a project shows. A line that is fully matched, or has nothing sensible on the record, gets nothing. It answers through one tool, `relate_lines`, so the call goes through `IChatModel` like the chat's do.
4. **The code turns that into rows.**
   - A name or number that isn't on the list is dropped. So are a skill the line already matched, an answer for a line that wasn't sent, and a second answer for the same line. Everything the page shows is then copied from the record.
   - The sentence's own project comes first, then others that show the skill, as for a matched skill: up to three in all for related skills, two for the closest ones, and "more".
   - A skill named both ways counts as closest. A skill that no project shows appears with its note and no project.
   - A project already shown on the line is repeated only when the sentence comes from it or the skill has no other.
   - A role gets a row of its own, and so does a sentence from work that shows none of the named skills.

The sentences come from each role's summary and each project's summary and story, split the same way as a posting's paragraphs, without headings or Markdown marks.

| Line | Matching words show | The chat model picks | The page then shows |
| --- | --- | --- | --- |
| Azure SQL or another relational database | Azure SQL, one project | SQL Server and a sentence | "Reporting API for internal dashboards", with "Wrote parameterised SQL Server queries behind an ASP.NET Web API." |
| C# and identity and access management | C#, three projects | OAuth 2.0 / OpenID Connect and a sentence | "Multi-tenant sign-in and authorization", with "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping." |
| Gradual releases with feature flags | Nothing | A sentence only | "Live migration of the order platform to Azure SQL", with "Released in stages behind feature flags, so each step could be rolled back." |
| Experience with multi-tenant SaaS products | Nothing | A sentence only | "Contoso Ltd.", with "Backend developer, then technical lead, on Contoso's multi-tenant order management SaaS." |
| 10 years in enterprise software | Nothing | The Contoso role | "Contoso Ltd., 2018 to now" |
| Experience with Okta | Nothing | OAuth 2.0 / OpenID Connect and a sentence, as closest | The same project and sentence as identity and access management, under "Closest on record" |
| Nomad for container orchestration | Nothing | Kubernetes, as closest | No project, only the skill's note: "Used occasionally; no project on record." |
| Kafka or another message broker | Nothing | Nothing | The line goes under "Worth asking about" |

### Which sentences the chat model reads

Much of what someone has done is in no skill name or title, only in the descriptions. In the chat, searching those raised useful answers to questions in other words from 9 to 32 of 32 ([#144](https://github.com/philhutch/OnRecord/pull/144)). Here there are three ways to get them to the chat model, and a trial chooses one before anything is built on it:

| Version | The chat model reads | For | Against |
| --- | --- | --- | --- |
| **Everything** | Every sentence on the record | Nothing is out of its reach | It has to find the few that matter for each line by itself, and the whole record goes out with every posting |
| **Shortlist** | Only the passages the search picked | Less to read, and the cost hardly grows with the record | What the search misses can't be found, and a similar tool may come without its sentence |
| **Everything, with pointers** | Every sentence, and which ones the search picked for each line | Nothing is out of its reach, and it knows where to look first | It may stop at the pointers, as the chat did at first ([#147](https://github.com/philhutch/OnRecord/issues/147)) |

The rest is the same in all three: the lines, the skills, the roles, the titles, the code's checks, and the prompt apart from one sentence about the pointers.

**A first check, without the chat model.** The live search ran on 32 made-up lines about work that only a description shows ([the lines](https://github.com/philhutch/OnRecord/pull/133)). The passages it picked held the right one for 30 lines on a record of 18 projects, and for 27 on a record of 100. For a posting of 12 lines, they came to about 47 of the 65 passages on the small record, and 72 of 311 on the large one. So a shortlist saves little on a small record and loses some work on a large one. The trial has to show whether the chat model finds more when it has less to read.

**How the trial decides.** These rules are set before the first run:

1. A version that breaks a limit in [the table below](#what-the-cases-pass-and-fail-on) is out. So is one that is too slow: with ten lines, at least 19 in 20 calls must finish within the time limit of 15 seconds.
2. Of the rest, the one that finds the right work on the most lines is built. That means the first three kinds of line in the table, counting every run.
3. Versions within 3 lines in 100 of the best count as equal, because the same prompt varies by a few lines from run to run. Of those, the one that sends the chat model the least is built.
4. If none is left, nothing is built on it, and this plan changes first.

Time and cost count for a posting on its own. The provider can cache the part of a prompt that is the same for every posting: the whole record for "everything", but only the skills, roles and titles for a shortlist. By default the copy lasts five minutes and costs a quarter more to write, so it only pays off for a site that gets a posting every few minutes. The trial therefore also reports what each version would cost with a cache, but doesn't choose by it.

A long posting may take too long in any version. The one with 60 requirements shows whether the lines have to be split over calls that run at the same time and come back as one result. Making the model think less to save time isn't tried, because accuracy comes first.

### The order of the projects

A skill such as C# can have ten projects, and a line shows three. In `match_requirements` the newest come first. Here, the projects that show the most of the line's skills still come first, but after that the local search puts the closest to the line first.

In the first check, with "C# and" put in front of the same 32 lines, the right project was among the first three for 27 lines, against 4 with the newest first. With 100 projects it was 22 against none. This can't add a wrong link: each of those projects shows the skill, whatever the order. The trial checks it once more on its own lines. The new order is built if the right project is among the first three on at least 10 more lines in 100 than with the newest first. Otherwise the newest stay first.

### When the chat model can't be used

When it is turned off, late, refused or out of budget, the local search stands in for it:

- **A line with matching words** shows its projects in the same order, with no related work.
- **A line without any** shows the search's best find, if its score is high enough: the project, or the role's employer, and the sentence closest to the line.
- **The label is always "Closest on record, picked by AI",** because the search can't tell the same work from similar work. The group's heading says "Closest on record" as well. The row never has a skill name or dates.
- **Every other line** goes under "Worth asking about", with the usual note.

![The result for the same posting without the chat model: the same matching words, three lines with the closest work found by the local search and a sentence quoted from each, and four lines with no match, Okta among them](design/job-match/local-search-only.png)

This picture shows what the live search really finds for the example posting. In the other pictures only the order of the projects is real. Their related work was picked by hand, because the chat model's part hasn't run yet.

The trial sets the score a find needs, on the lines that aren't held back. That costs nothing, because the search makes no calls. The stand-in is built only if all of these hold on the held-back lines without matching words, the only ones it can add a row to. Otherwise the visitor gets matching words only.

- At least 8 in 10 of its rows are right.
- It shows the right work for at least 4 in 10 of the lines whose work is on record in other words or only in a description. Without this, a score so high that almost nothing shows would pass.
- At most 2 in 10 of the lines with nothing on record get a row.

In the first check, a score of 0.45 gave 19 rows for the 32 lines, 16 of them right, and none for 12 lines with nothing on record. With 100 projects it gave 22 rows, 18 of them right, and one for those 12 lines.

### Why it works this way

- **The worst case is a weak link.** A pick is never evidence: it doesn't change which words are highlighted, or whether a skill counts as shown. And neither model can add a skill, project, date or sentence that isn't on the record. They will sometimes pick something that isn't a good fit, and the page accepts that. Their picks have their own label, and show the skill or sentence that links them and the skill's note, so the visitor can judge.
- **AI points and never writes.** In the trials for [#134](https://github.com/philhutch/OnRecord/issues/134), some chat answers added a detail the record doesn't have even with the right project open. None of the chat model's own words reach this page, so that can't happen here.
- **A posting can hold instructions to the chat model.** It can only answer with names and numbers from the list, so the most they can cause is a poor pick on that visitor's own page.
- **Years.** A line that asks for years can link to a role, shown as "Contoso Ltd., 2018 to now". When only part of the job fits, such as leading a team, the chat model is told to pick the sentence that says so instead. The page never adds years up, and never puts a role's dates beside a skill or a sentence: "Technical leadership" next to "2018 to now" would claim more years as a lead than the record does.
- **Cost.** The local search is free. A call to the chat model is counted here at 2,500 tokens out, thinking included, and what goes in depends on the version. With a small, low-cost model at $0.10 and $0.50 per million tokens, 1,000 postings cost about:

  | Record | Everything, with or without pointers | Shortlist |
  | --- | --- | --- |
  | 70 skills and 20 projects | $2.40 (11,500 tokens in) | $2.05 (8,000 tokens in) |
  | 70 skills and 100 projects | $5.90 (46,500 tokens in) | $2.25 (10,000 tokens in) |

  These are estimates without a cache, to be checked with the first real calls. The chat's calls always ask for one, so this call needs a way to leave it out. The trial's posting with 60 requirements sets the most a call may return.
- **Budget.** Each call reserves its tokens from the same daily budget as the chat. When less than a quarter of it is left, the local search stands in, so that matching can't use up the chat's share.
- **Settings.** The chat model's part and the stand-in each have a switch, and both start off. The chat model gets a time limit, 15 seconds by default. In earlier trials, a call that checked an answer against project text usually took about 5 seconds, and 9 at the slow end. This one hasn't been timed yet. The visitor sees the chat's waiting message meanwhile.
- **Without the local search.** When `Chat:Search:ModelPath` isn't set, or the search fails, the newest projects come first, the chat model reads everything, and nothing stands in for it. If the trial rules "everything" out, the chat model's part stays off without the search.
- **Shared with the chat.** The chat already answers "Has Jordan Sample worked with Okta?" this way, so both use the same search, the same list of skills (`ListSkills`), the same written rules for "related" and "closest" (`RelatedWorkText.Rules`, in [#136](https://github.com/philhutch/OnRecord/pull/136)), and the same labelled cases. Only the way the chat model is called differs: the chat relates one skill inside its normal lookups, and job match relates every line in one call and also points to sentences.
- **No product is hard-coded.** Nothing maps Okta to OpenID Connect: not the code, not the prompt, and not an alias in the skills data. An alias would also count as a match, so the page would highlight Okta as if it were on the record. The prompt explains "related" and "closest" in general words and names no product. The only skill names the chat model gets are the ones on the record and the ones in the posting, and it uses what it already knows to connect them. So a product nobody planned for works the same way.
- **Quality is tested before it goes live.** The [evaluation suite](evaluation.md) gets a new kind of live case: a requirement line, and the skills, sentences or roles that are related, closest or wrong for it. A site keeps both switches off until its own cases pass and someone has read the picks. Each run prints every line with its picks, passed or not, because a check can pass on a pick that still reads badly.

### What the cases pass and fail on

Missing real experience counts as the worse mistake. The answers are labelled, and the limits set, before the trial's first run.

Each case runs three times, because the same prompt can give different picks on a repeat run, and every run counts towards the limits. The lines run together, about ten at a time, as they would in a posting, and in reverse order in one of the three runs. If the chat model swaps the evidence of two lines, both sentences are real and only in the wrong place. The code can't notice that, so the cases have to.

The products in the cases are samples of what a visitor might ask for, so passing on Okta alone proves little. The cases cover many products across sign-in, databases, languages, cloud and tools. A third of them are held back: they aren't looked at while the prompt is being tuned, and the limits apply to them on their own as well.

| Line | Passes | Fails | Limit |
| --- | --- | --- | --- |
| The record shows it, in other words: "Guiding other developers" | The right skill is picked, as related or closest | It isn't picked | 9 in 10 must pass |
| Only a description shows it: "Gradual releases with feature flags" | A sentence that shows it is picked, as related or closest | No such sentence is picked | 9 in 10 must pass |
| The record shows something similar: "Experience with Okta", "PostgreSQL or MySQL" | The skill is picked as closest | It isn't picked, or it is called related | 8 in 10 must pass, and at most 1 in 10 called related |
| Nothing sensible is on the record: "Fluent in French" | Nothing is picked | Anything is picked | At most 2 in 10 get a pick, and at most 1 in 30 one called related |
| All lines together | A skill, sentence or role that is shown fits its line | It doesn't | 8 in 10 of everything shown must fit |

Each case also lists everything else that would fit: other skills, sentences and roles. If a run shows something that isn't listed, someone who can't see which version picked it decides whether it fits. A sentence that doesn't fit fails the line, because the visitor reads it as the reason. A skill or role that doesn't fit leaves the line as it is, but counts in the last row, so a version can't do well by naming a lot. A line that comes near something on the record, such as managing a team when the record shows leading one, isn't used as a case with nothing on record.

These have no allowance, and are checked by ordinary tests as well: something on the page that isn't on the record, a sentence that isn't word for word or sits beside work it doesn't come from, a pick without its label or under a line it wasn't given for, wording that says a requirement is met or that the person used the product asked for, or a skipped line sent to the chat model. Another ordinary test fails if the prompt contains the name of a product from the cases.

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
          "quote": "Wrote parameterised SQL Server queries behind an ASP.NET Web API.",
          "sources": [
            { "kind": "project", "title": "Reporting API for internal dashboards", "anchor": "project-reporting-api", "skills": ["SQL Server"] }
          ],
          "notes": []
        }
      ]
    }
  ],
  "relatedBy": "chatModel",
  "skipped": ["Four weeks of vacation"]
}
```

- **`MatchJobPosting`** in Application is a use case, not a lookup, so `RecordQueries` stays free of models. It reads the posting, then uses the same matching as `match_requirements`, with two additions: where each match is in the line, and a status for each skill ([#5](https://github.com/philhutch/OnRecord/issues/5), done in the same step).
- **The local search** is the chat's own `RecordSearch`, with the passages it read at startup. It gets a second method, which returns the passages for a line, each with its role or project, its sentences and its score, instead of hints. The MCP server doesn't use it.
- **Highlights.** Every matching word is kept, even when two belong to one skill, such as "OAuth" and "OpenID Connect". Today's lookup keeps one term per skill. When matches overlap, the longest wins, then the first. Skills are still counted once for projects and notes.
- **Evidence belongs to a skill, not a line.** Each match has its own status, and each source names the matched skills it shows. Projects are ranked as in `match_requirements`, with one change: a project that shows a skill not yet covered goes first, so every skill with evidence has a project beside it. If the trial keeps [the new order](#the-order-of-the-projects), there is a second one: among projects that show equally many of the line's skills, the closest to the line goes first. If not, it's the newest, as today. Every project is sent, best first. The page shows three, or more when a line needs them to cover every skill, and the "more" button opens the rest.
- **`related`** has one entry for each row. `link` is `related` or `closest`. `quote` is one sentence from the record, or null, and always comes from the first source. `skills` is empty when only a sentence or a role was picked. A role's `title` is its employer, with the dates only when the role was picked for a line about years. That differs from the chat's own sources, which start with the job title. `notes` holds the picked skills' own notes, each with its skill's name, and `sources` is empty when no project shows them. When the local search stands in, `link` is always `closest` and `skills` is empty.
- **`relatedBy`** says who picked the related work: `chatModel`, `localSearch`, or null when neither could. The page takes [its introduction and heading](#what-the-visitor-sees) from it.
- **Outcomes.** `Matched`, `NoRequirements`, `Rejected` (blank, too long, too many lines or only a link) and `LimitReached`, with the same status codes as `POST /chat`: 200, 200, 400 and 429.
- **Limits.** 8,000 characters and 60 requirement lines for a posting, and 20 postings an hour for each visitor. All three are settings, and postings are counted apart from chat questions. The line limit is there for the related work: 60 lines take the local search about a second, and the chat model's answer has to have room for all of them. The human check applies as it does to the chat. `Matched` and `NoRequirements` count towards the hourly limit and the conversation's turn limit. `Rejected` counts towards neither.
- **Log.** `Matched` and `NoRequirements` are saved as one turn in the visitor's conversation, masked and kept like any other. The answer is saved as plain text, with the AI's picks marked, so it can go with a contact message. Seeing which postings gave nothing shows where the reader needs work.
- **Link tag.** `source` works as in `POST /chat`, so a visitor who starts with a posting is still counted under the link they came from.
- **The chat never sees the posting.** The chat sends earlier turns back to the chat model as context, so match turns must be left out of that. In their place goes one line built from the record: which skills matched, without the AI's picks. Without this, one posting would add up to 8,000 characters of someone else's text to every later question.
- **How a match turn is told apart.** Its `ToolsCalled` holds `match_job_posting`, which every store already saves. The skills line goes in a new optional field on `ConversationTurn`: a nullable column in SQLite, added the way `source` was, and a property in Azure Tables. A store that doesn't know the field loses only that line. The turn is then left out completely, never sent as it is.
- **"Ask about this" is the exception, on purpose.** The visitor sends one line, of at most 300 characters, as their own question. From then on it is an ordinary turn, just as if they had typed it, and stays in the history so that "Tell me more" works. The chat's evidence rules apply to it like any other question.
- **Telemetry** gets counts, timing and who picked the related work, never the text.
- **Screen readers.** Most don't announce highlighting, so each line is followed by hidden text: "Matched: C# and .NET." Each "Ask about this" button also names its line. Labels such as "Closest on record, picked by AI" are text in the page, not added by the stylesheet, so they are read out, copied and translated with the rest.
- **Paste box limit.** The box has no `maxlength`, because browsers cut a long paste without saying so. The limit is in a `data-` attribute and the script checks it.
- **Page.** The script puts posting text in with `textContent`, never as HTML. The result's wording lives in a `<template>` in `index.html`, so a site can rewrite it.

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| Highlight matching words | True for every line, even one the engine only half understands | A tick or cross for each line, or a score out of 100. Both claim more than the lookup knows |
| Matching words first, without a model | Free, the same every time, works when the chat model is down, and shows the visitor exactly which words matched | A model that reads the whole posting and writes the comparison. It reads more naturally, but it words the claims itself, so it can overstate or understate the fit, and it can drop or reword a requirement |
| Then AI looks for related work, on every line | Different wording hides real experience on matched lines as well as missed ones. One project out of three makes the person look less experienced | Matching words only, or AI only for lines with no match or few projects. Each leaves some experience hidden. More aliases in the knowledge folder help, but nobody can list every wording |
| The local search finds, and the chat model decides | Each does what it is good at. The search compares every line with the whole record, on the server and for free. The chat model tells the same work from similar work, and knows what a product is for | The local search alone. It would cost nothing, but it found only 3 to 5 of 10 similar tools in the trials for [#134](https://github.com/philhutch/OnRecord/issues/134), and this page needs 8. Or the chat model alone, which [the trial](#which-sentences-the-chat-model-reads) compares with it. A second local model that re-ranks the finds ([#145](https://github.com/philhutch/OnRecord/issues/145)) would do part of what the chat model already does |
| Projects closest to the line first, if the trial agrees | A line shows three, and the newest three may have nothing to do with the rest of it | The newest first, as in `match_requirements`. In the [first check](#the-order-of-the-projects) that left the right project out of the first three on 28 of 32 lines |
| The local search stands in when the chat model can't be used, if the trial agrees | Work described in other words still shows, under wording that claims less | Matching words only. It can't show a weak link, but a busy day would make the person look less experienced |
| The AI points to skills and sentences, and the record supplies the words and the projects | Every link is backed by the record and says why it is there: the skill it shows, or a sentence. Reading the descriptions finds work that no skill name mentions | Skill names and job titles only. About a third cheaper, but "feature flags" would look like a gap. Or the model writes a reason for each pick, which could add something the record doesn't say |
| One sentence under each pick | It shows what the link is for before the visitor opens it | The link alone, or the whole passage, which would make the result for a long posting much longer |
| One response, after the chat model has answered | A line never appears as a gap and then moves to "Related on record" while someone is reading it | Showing the matching words at once and adding the picks a few seconds later. It feels faster, but the page changes under the reader |
| Lead with the closest work, and mark it | A gap can end the visit. Similar work gives the visitor something to open or ask about, and the mark keeps it honest | Showing only clear links. Fewer weak ones, but it hides experience that carries over, and nobody asks about what they can't see. Or one label for everything, which would pass a similar tool off as the same one |
| Gaps are shown, with "Ask about this" on every line | A visitor who finds a hidden gap stops trusting the rest, and many "gaps" are only wording | Leaving them out, or folding them behind a count |
| The result is part of the chat | Follow-up questions, saving, copying and "New chat" already work there | A page of its own. Easier to link to, but a second place to build and style |
| Matching runs on the server | One matcher, shared with the MCP server and tested once. The owner can see which roles bring visitors | In the browser. The posting would never leave the device, but the matcher would exist twice and could drift |
| Years aren't compared | Dates of projects aren't years with a skill | Adding up project dates, which overlap and have gaps |

## Build steps

1. **Trial: what the chat model should read.** On a test branch, before anything is built on it.
   - The three [versions](#which-sentences-the-chat-model-reads) run on the real model with the same made-up postings: about 120 labelled lines, 30 of each kind in [the table above](#what-the-cases-pass-and-fail-on), laid out as twelve postings and run three times. One posting with 60 requirements sets the output limit, and shows whether long postings have to be split.
   - The example person has only three projects, so the record is a larger made-up one with about 20 projects and 60 skills, like the one from [#134](https://github.com/philhutch/OnRecord/issues/134). That one decides. A second round with 100 projects shows whether a large record needs a different version.
   - It measures the picks, the tokens, the time and the cost. For work that only a description shows, it also reports whether the chat model was sent the right sentence, and whether that came from the line's own ten passages or from another line's. That tells a miss by the search from a miss by the chat model. The held-back lines include some where the search ranks the right passage below its first three, or outside the ten.
   - The local search's own two jobs, [the order](#the-order-of-the-projects) and [standing in](#when-the-chat-model-cant-be-used), are checked on the same lines.
   - The lines, their answers, the limits and the rules are committed before the first run. The calls cost a few dollars at most. If no version keeps within the limits, this plan changes first.
   - It settles three things: what the chat model reads, the order, and whether the local search stands in. This page is then updated to match, before anything is built.
2. **Engine and API.** Matching words only, with the projects in the order the trial chose: the reader, `MatchJobPosting`, a status for each skill (#5), `POST /match`, limits, log and history rule. Tests with the example person and a set of made-up postings in `examples/postings/`, also laid out the way job sites leave them after copying: without bullets, or with requirements under "What you'll do". Some mix in what doesn't belong, such as a company name and a contact line in a bare list, or pay among the requirement bullets. [`AGENTS.md`](../AGENTS.md) says what the local search may do, so it gets a line for job match.
3. **Page.** Paste box, long-paste handling, result, "Copy chat" and saved chats. Updates the [design guide](design.md) with the highlight and the result rows.
4. **Related work.** The version that won the trial, the stand-in if the trial kept it, their settings, the new evaluation cases, the related rows and the notice wording.
5. **Release.** Each site then picks it up with its version bump and its own wording, and turns on related work once its own evaluation cases pass and someone has read the picks.

A knowledge folder may need a small fix first. A match on an alias is highlighted like the skill itself, so an alias has to be another name for the same thing:

- **An ordinary word,** such as `rest`, is replaced by `rest api` and `restful`.
- **Another practice or product,** however close, becomes a skill of its own if a project shows it. If none does, it goes, and AI can find it as related work. The example person needs this too: `domain-driven design` is an alias of Clean Architecture there, and `entra id` of OAuth 2.0 / OpenID Connect. Step 2 goes through all of them, and what goes becomes a test case for related work in step 4.

The [format guide](knowledge-format.md) will say so.

## Done when

- Each made-up posting gives exactly the expected requirement lines, matches and skipped lines.
- No text in the result says or implies that a requirement is met.
- A line with one evidenced skill and one listed skill, such as "C# and Kubernetes", never shows a project as evidence for both.
- A line with two names for one skill, such as "OAuth or OpenID Connect", highlights both.
- Equal opportunity, pay and "To apply" lines after the last bullet are skipped with no heading above them.
- A posting over 8,000 characters stays whole in the paste box.
- A bare list works with bullets, without them, and on one line, and keeps the skills that aren't on record.
- Tests with a unique phrase in the posting show that it never appears in a chat model call after a match. After "Ask about this", only the chosen line does.
- The related work call holds only the closed list and the lines read as requirements, with emails and phone numbers masked. A skipped line never appears in it. Tests read the request itself, also for a bare list with a company name and a contact line, and for pay among the requirement bullets.
- "Experience with Okta" shows OAuth 2.0 / OpenID Connect and its project under "Closest on record", with Okta not highlighted.
- "Nomad for container orchestration" shows Kubernetes and its note under "Closest on record", with no project.
- No product used as a test case appears in the code, the prompt or the example person's aliases, which are all other names for the same skill. The held-back cases pass too.
- "C# and identity and access management" shows the sign-in project as related, with its skill and sentence. If the trial kept the new order, it is also the first of the line's C# projects. If not, those stay newest first.
- "Gradual releases with feature flags" shows the order platform migration and its sentence about them, although no skill on record names them.
- Every sentence shown is word for word on the record, and comes from the first project or role beside it.
- A role never shows its job title, and its dates never sit beside a skill or a sentence.
- "Ask about this" on the identity and access management line gets an answer about the sign-in work, not the approved answer about moving into management, which shares a keyword.
- Every pick has its label, in words, on the page, in a copied chat and in the saved turn. One that is only close is never shown as related.
- With a fake model that returns names or numbers not on the list, repeats a matched skill or returns broken data, none of it reaches the page.
- With a fake model that answers the lines in another order, twice, or for a line that wasn't sent, each pick is still under its own line, and each sentence beside the work it comes from.
- In the live cases, a sign-in line and a staged release line in one posting each get their own sentence, in either order.
- With the chat model off, late, refused or out of budget, the local search stands in, if the trial kept that part. Every row it adds is marked as closest, and so is their heading.
- Nothing in the result says that the record doesn't mention something, whichever version the trial chose and whoever looked.
- With the local search off or failing as well, the result is the same as matching words only.
- With less than a quarter of the day's budget left, the chat still answers.
- The result works at 390 px, by keyboard, in both themes and in contrast themes. With a screen reader, a listener can tell which words of "C#, Kafka and Terraform" matched.
