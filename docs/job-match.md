# Job match design

A visitor pastes a whole job posting and sees what is on record for each requirement. This page is the design, with the reasons. [`POST /match`](#how-it-works) finds which words of a posting are on record, and [the page](#what-the-visitor-sees) takes the posting and shows the result. The AI's part, [related work](#related-work), is a setting that starts off. [A trial](#what-the-chat-model-reads) settled what the AI does, and [the build](#how-the-build-did) kept to the same limits.

Tracking issue: [#33](https://github.com/philhutch/OnRecord/issues/33). Where it fits in the visitor's journey: [web-front-end.md](web-front-end.md). Written with the made-up example person.

![The real page: the paste box, then the result in the light and dark themes. Requirements have the matching words highlighted and the projects that show them. Work picked by AI is under seven of the lines, most of it with a sentence quoted from the record, and one pick is marked as the closest on record. One skill is listed with no project, and three lines have no match](design/job-match/wide.png)

![The real page on a phone: a posting pasted into the chat by mistake opens in the paste box, then the result in the light and dark themes](design/job-match/phone.png)

The posting is [`northwind-backend.txt`](../examples/postings/northwind-backend.txt). The related work in the pictures is what the chat model picked for it in one of the three runs of [the evaluation](#how-the-build-did). The other two runs each differed on one line.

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

1. **Open.** The "Match Jordan Sample to my job posting" chip swaps the ask box for a paste box. "Back to chat" returns with nothing lost, and "Back to your posting" leads to the paste box again while a posting is in it.
2. **Or paste into the chat.** The ask box would cut a long paste at 1,000 characters, with what is in it already, without a word. Instead, the whole pasted text opens in the paste box, with a line that says why. A posting that was in there already is kept, with a button that swaps the two. The script reads the paste itself, before the ask box can cut it.
3. **Result.** It appears in the chat, so it is saved, copied and cleared with it. The visitor's message shows the posting's first line, shortened to about 80 characters, with the rest folded away. Required lines come before nice-to-have ones. The heading is "What's on record for this posting", with no count such as "6 of 9", because a count reads as a score.

| Group | What is in it | What each line shows |
| --- | --- | --- |
| Found on record | Lines with at least one skill that a project shows | Highlighted words, up to three projects linked to the resume, best first, "3 more" to open the rest in place, and the skill's own note |
| Related on record | Lines with no matching words, where AI picked something related | The line, and the related work, or the skill's note when no project shows it |
| Listed, with no project to show it | Lines whose only matches are skills without a project | Highlighted words and the note |
| Worth asking about | Every other requirement line | Only the line. The heading's note says "No match found for these. Ask, and the chat will look further." |

That note is always the same. The page never says that the record doesn't mention something, because the matching words and the AI can both miss it.

The introduction says whether AI looked at the lines:

| The chat model | Introduction, after "Highlighted words are on Jordan Sample's record." |
| --- | --- |
| Answered | For the rest of each line, AI points to related work, quoted word for word. "Closest on record" means similar, not the same, so ask to see how close it is. |
| [Can't be used](#when-the-chat-model-cant-be-used) | The rest of a line isn't checked, and neither are years of experience. |

Without the chat model there is no "Related on record" group. When it is switched off, the notice under the paste box leaves out the AI as well.

A line in the first three groups can also have rows of related work. A row starts with a label, then the skill names in bold, then the projects that show them, then one sentence from the record that shows why:

> Closest on record, picked by AI: **OAuth 2.0 / OpenID Connect** · Multi-tenant sign-in and authorization
>
> "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping."

- **The sentence is the record's own,** whole and word for word. It comes from the first project in the row, and starts with "From the first:" when there are others. The resume page shows only a project's summary, so without the sentence a visitor could open the link and not find what it was for.
- **Some work is only in a description.** Then the row has no skill name: "Gradual releases with feature flags" leads straight to the project and its sentence about them.
- **A project that shows only some of the named skills** says which.
- **A role shows its employer,** and its dates when the line asks for years. It never shows the job title, which often covers only the later part of a job. A line that asks for years can show three of them, because one job beside "fifteen years" would look like a gap.

There are two labels, always in words. The second also has a dashed edge.

| Label | When | Example |
| --- | --- | --- |
| Related, picked by AI | The record shows what the line asks for, in other words | "Guiding other developers" and Technical leadership |
| Closest on record, picked by AI | The record shows a similar tool, or work close to it | "Experience with Okta" and OAuth 2.0 / OpenID Connect |

Every line has "Ask about this", because part of a matched line can be open too, such as Kafka in "C#, Kafka and Terraform".

When a line matches a skill by another name than its own (an alias, such as `serverless` for Azure Functions), the page shows the skill's own name beside the matched words ("serverless: Azure Functions"), also without a `note`. When a line matches several skills, each one keeps its own evidence. A project that shows only some of them names which. A skill with no project says so under the line: "Kubernetes: listed, with no project to show it."

4. **Ask about this** sends that one line to the chat as a normal question, for example: `The posting asks for "Kafka or another message broker". Does Jordan Sample have that?` When AI picked something, the question names it, so the chat can start from there. For related work: `The posting asks for "C# and identity and access management". What has Jordan Sample done along those lines, such as OAuth 2.0 / OpenID Connect?` Only when all of it is closest work, the question says so: `The posting asks for "Experience with Okta". What has Jordan Sample done that's close, such as OAuth 2.0 / OpenID Connect?` The first build asked for close work both times, and then the chat said that the sign-in work was something else than identity and access management. When only a sentence was picked, it names the project instead, or the employer when the sentence is about a role. The chat's evidence rules and limits apply. This is where years, soft skills and different wording get a proper answer. Lines over 300 characters don't get the button.
5. **Next steps.** Chips for the project that is beside the most lines, matched or picked by AI, contacting the person, and matching another posting. "Contact" is an email link until the contact form ([#17](https://github.com/philhutch/OnRecord/issues/17)) exists.

Other cases:

| Case | What happens |
| --- | --- |
| No requirements recognised (`NoRequirements`) | "I couldn't find any requirements in that. Try pasting just the list of what they're looking for." The text stays in the box |
| Only a link (`Rejected`) | "Please paste the posting's text. I can't open links." |
| Over 8,000 characters | The counter says how far over it is, and "Match posting" waits. Nothing is cut |
| More than 60 requirement lines (`Rejected`) | "That's more than 60 requirements. Try pasting the ones that matter most." The text stays in the box |
| Limit reached (`LimitReached`), something fails (`Unavailable`), or the server is down | The usual message. The text stays in the box |
| The chat model is down, slow or out of budget | [Matching words only](#when-the-chat-model-cant-be-used), and the introduction says that the rest isn't checked |
| The chat model got to only some of the lines | Those keep their related work. [Each of the others](#when-the-chat-model-cant-be-used) says "AI didn't get to this line" |

## Reading a posting

No model reads the whole posting. `PostingReader` in Application sorts its lines with fixed lists of words. It also asks whether a line names a skill on record, but only to settle a doubt, so that a match isn't lost.

1. **Lines first.** A bullet can be one of many signs, a number, a letter, or an emoji, also on a line of its own above the text. Markdown marks are taken off. Lines that were cut at a fixed width, as in a PDF or an email, are put back together. Paragraphs are split into sentences.
2. **Headings.** A line is a known heading only when all of its words are on the lists for headings, such as "What you'll bring", "Qualifications" or "Nice to have". "Strong SQL skills" is a requirement, not a heading. A line that leads into a list, such as "You have:", is a heading too, and "Requirements: 5+ years of C#" is both. So is "Required skills (C#, Kafka)", because its brackets hold a skill on record, years of experience, a degree or a list of names. A heading with any other remark, such as "Requirements (please read before applying)" or "Requirements: Salary $90,000", is among the skipped lines. So is one with a single name in brackets, unless that is a skill on record, because "Languages (English)" and "Skills (Backend)" look alike. Some lines say something although all of their words are on the lists, such as "Willing to travel", "Experience in a similar role" and "Certification is a plus". They aren't headings. In a list without bullets, neither is one word that is a skill on record, such as "Accessibility", and "Education: a degree" is one more line of the list.
3. **With a requirements heading,** the lines under it and under nice-to-have headings are the requirements. Everything else is skipped: company, duties, benefits, pay, how to apply. Every bullet counts, except those inside one such as "Travel:" or "Benefits:", and the requirements go on below them. A line above or below the bullets has to ask for something, with a word such as "experience", "must", "years" or "an asset", or name a skill on record without being a whole sentence. So "Experience with Terraform is a plus" stays, and "We use C# every day." goes. When there are no bullets, every line counts, up to where the benefits start.
4. **Without one,** every bullet counts, except under a duties, benefits or company heading. So does a sentence that asks for something, and a line below the first that names a skill on record without being a whole sentence. Under a duties heading, a line counts when it asks for something or names a skill on record. "Other duties as required" asks for nothing. When that gives nothing either, all of the duties count.
5. **A heading in unknown words** is judged by its list. Below the requirements it ends them, unless a line in it asks for something or names a skill on record, or such headings divide the requirements: "Requirements", then "Backend" and a list, then "Frontend" and a list. Anywhere else, at least half of its lines have to do so. A list that is at least a third about benefits, pay or the company, with fewer lines that ask for something, is always skipped.
6. **Just a list.** With no known heading and no bullets, when every line is short, every line counts. This covers a visitor who pastes only the skills: "C#", "Kafka" and "Terraform" give three rows, and so does "C#, Kafka, Terraform" on one line. The two that aren't on record appear under "Worth asking about". A comma in brackets or in an amount, as in "message queues (Kafka, RabbitMQ)" and "budgets over $250,000", divides nothing. The other rules go for a list on one line too, so "Benefits: pension, dental, vacation" gives nothing.
7. **Closing lines.** Benefits, pay, equal opportunity statements, contact details and "To apply" lines are skipped wherever they are, unless they are bullets under a requirements or nice-to-have heading. They are known by a list of phrases, an amount of money or an email address. "Experience with pension systems" and "Health care background" are about the work, not a benefit, so they stay.
8. **Nice to have.** A line is one under such a heading, inside a list that starts with "Any of these is an asset:", or in its own words: "Kafka is a plus". "Must" or "required" in the line wins over all three, because a line such as "You must be entitled to work in the US." often closes a list of nice-to-haves. "Not required" and "weekend work as required" don't, but they only take back their own part of the line: "You must travel as required", "C# is required, Kafka is not required" and "No sponsorship is available and a work permit is required" are requirements. Behind a "no", an "and" starts a new part, unless a word such as "experience" or "knowledge" is before it: "No knowledge of accounting and finance is required" is a nice-to-have. A heading for both, such as "Essential and desirable", is one for requirements, and only the lines that say so themselves are nice-to-haves.
9. **Skipped lines** are counted at the end and can be opened, so nothing disappears silently. Known headings aren't among them, because they say nothing that a visitor could miss, except when they say more in brackets or behind a colon or a dash, or name a skill on record: "Skills (nice to have)", "About accessibility". A requirement that is there twice is shown once, and one in both lists isn't a nice-to-have.

The made-up postings in [`examples/postings/`](../examples/postings/README.md) show one layout each, with every line that has to come out of it. The rules were also run on [two public sets of postings](https://github.com/philhutch/OnRecord/tree/claude/project-thread-nqiq29/experiments/PostingReaderCheck), to find the layouts and headings that nobody would think of. None of the 12,218 postings failed, and at least one requirement was found in 99.7% of the 10,000 from a job board for developers and in 98.3% of the 2,218 for tech jobs on LinkedIn. That shows that the reader finds a list, not that every line is right. The rules had small corrections after that.

It reads form and fixed words, not meaning, so it will be wrong sometimes. In a list without bullets, a heading that isn't on the lists can let benefits in, or end the requirements too early. The visitor can see both: a benefit has no match and lands under "Worth asking about", and a requirement that was missed is among the skipped lines.

The reader only knows English headings and phrases. Postings in other languages are part of [#166](https://github.com/philhutch/OnRecord/issues/166), which needs an approach without a word list for each language.

## Related work

After the matching, the chat model reads the requirement lines beside everything on record. For each line, it says what on the record is related, what is only close, and what isn't worth showing. It knows what a product is for, so it can tell that Okta and OpenID Connect are for the same job.

Every requirement line goes to it. That includes a line that already shows three projects, because they can all be there for one word: in "C# and identity and access management", they are there for C#.

The small model that already runs inside the chat API ([search.md](search.md)) has a part too. It puts [the projects closest to the line first](#the-order-of-the-projects), for free.

### What happens to a line

1. **The chat model gets** the requirement lines, numbered, and a closed list from the record:
   - every skill: name, aliases, note, and whether a project shows it
   - every role: title, employer and dates
   - every project: title
   - every sentence that describes those roles and projects, numbered

   After each line, it says which skills are on the page for it already (and which words matched when those aren't the skill's own name), or "none".

   It gets nothing else from the posting. Skipped lines never go to it, and emails and phone numbers are masked, as in the log. But the reader can take a company name in a bare list, or pay among the requirement bullets, for a requirement, and then that line goes too. So the notice under the paste box doesn't promise otherwise.
2. **It returns** an entry for every line:
   - any skill from `[on the page already]` that is only close (`only_closest`), because the line actually asks for a different product, framework or tool (such as a general alias beside another product, or a skill's name inside a different product's name) and does not ask for or accept the skill on record
   - for the rest of the line, up to two related skills, and up to two that are the closest on record
   - for each of those two kinds, the one sentence that shows it best, by its number and its first four words. It can stand alone without a skill
   - up to three roles, for a line that asks for years

   It is told to include work when it isn't sure, and to call it closest rather than related, including the sentence for any different product, language, framework or tool. When two skills fit equally well, it picks the one a project shows. A line that is fully matched, or has nothing sensible on the record, gets nothing. It answers through one tool, `relate_lines`, so the call goes through `IChatModel` like the chat's do.
3. **The code turns that into rows.**
   - A name or number that isn't on the list is dropped. So are a skill the line already matched (unless flagged in `only_closest`), any skill in `only_closest` that wasn't matched by the line's words, a role for a line that doesn't ask for years, an answer for a line that wasn't sent, and a second answer for the same line. "5+ yrs" asks for years, and "the fiscal year" doesn't. Everything the page shows is then copied from the record.
   - A matched skill flagged in `only_closest` is taken out of the line's highlighted matches and projects and shown in the line's closest row instead, so the page shows it as "Closest on record" rather than as found. The words stay in charge of what is found: the model can only move a matched skill to closest, never add a new found match.
   - An entry with only the line's number means that the chat model looked and found nothing. A line without an entry counts as [one it didn't get to](#when-the-chat-model-cant-be-used).
   - The chat model sometimes gives the number of the sentence next to the one it means. When the number and the first words don't agree, the words decide, if exactly one sentence starts that way. Otherwise the sentence is dropped.
   - The sentence's own project comes first, then others that show the skill, as for a matched skill: up to three in all for related skills, two for the closest ones, and "more".
   - A skill named both ways counts as closest. A skill that no project shows appears with its note and no project.
   - A project already shown on the line is repeated only when the sentence comes from it or the skill has no other.
   - A sentence from work that shows none of the named skills gets a row of its own.
   - Roles share one row, the latest first. They come only when nothing else was picked for the line. For "10 years in software, with at least two as a technical lead", the chat model picked a sentence about leading a team and a role. Beside each other, the role's dates would read as years of leading.

The sentences come from each role's summary and each project's summary and story, split the same way as a posting's paragraphs, without headings or Markdown marks, such as those of links and emphasis. A list item is split into its sentences too, with or without a full stop, and a sentence can start with a name such as .NET. Tables and code blocks are left out, also inside a list item or a quote, and so are blocks of HTML.

| Line | Matching words show | The chat model picks | The page then shows |
| --- | --- | --- | --- |
| Azure SQL or another relational database | Azure SQL, one project | SQL Server and a sentence, as related | "Reporting API for internal dashboards", with "Wrote parameterised SQL Server queries behind an ASP.NET Web API." |
| C# and identity and access management | C#, three projects | OAuth 2.0 / OpenID Connect and a sentence | "Multi-tenant sign-in and authorization", with "Added enterprise single sign-on per customer tenant and a resource-based permission model." |
| Gradual releases with feature flags | Nothing | A sentence only | "Live migration of the order platform to Azure SQL", with "Released in stages behind feature flags, so each step could be rolled back." |
| Experience with multi-tenant SaaS products | Nothing | A sentence only | "Contoso Ltd.", with "Backend developer, then technical lead, on Contoso's multi-tenant order management SaaS." |
| 10 years in enterprise software | Nothing | Both roles | "Contoso Ltd., 2018 to now" and "Fabrikam, Inc., 2015 to 2018" |
| Experience with Okta | Nothing | OAuth 2.0 / OpenID Connect and a sentence, as closest | The same project, with "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping." |
| Nomad for container orchestration | Nothing | Kubernetes, as closest | No project, only the skill's note: "Used occasionally; no project on record." |
| Java or Kotlin | Nothing | C# and a sentence, as closest | "Reporting API for internal dashboards", and "Fabrikam, Inc." with "Built internal reporting tools and APIs in C# and SQL Server." |
| Kafka or another message broker | Nothing | Nothing | The line goes under "Worth asking about" |

These are its real picks. The trial called SQL Server only close on the first line, and the first build often missed C# for "Java or Kotlin". One sentence each in the prompt fixed both: when a line says that any other of the same kind will do, one of that kind is related, and a programming language does the same job as another that is used for the same kind of software.

### What the chat model reads

Much of what someone has done is in no skill name or title, only in the descriptions. So the chat model reads every sentence on the record, with every posting.

[A trial](https://github.com/philhutch/OnRecord/blob/claude/project-thread-nqiq29/experiments/JobMatchTrial/README.md) on 29 December 2026 compared that with two ways to let the local search look first. It ran twelve made-up postings three times each: 90 lines with work on the record, and 30 with nothing. A third of the postings were held back until the prompt was final. The answers, the limits [in the table below](#what-the-cases-pass-and-fail-on) and the rules for choosing were fixed before the first run. Too slow meant that more than 1 in 20 postings took over 15 seconds.

| The chat model reads | Lines right, of 270 | With 100 projects instead of 20 | Something picked, on 90 lines with nothing on record | Slowest posting |
| --- | --- | --- | --- | --- |
| **Every sentence on the record** | **269** | **268** | **0, and 0 with 100 projects** | **13 seconds** |
| Only the passages that the local search picked | 258 | 253, below a limit | 2 and 1 | 14 seconds |
| Every sentence, and which ones the local search picked | 264 | 266 | 8 and 6 | 16 seconds, too slow |

- **What the search doesn't pick can't be found.** For work that only a description shows, the line was wrong every time the right sentence wasn't among the picked passages. With every sentence, it was right each of those times.
- **Pointing to the search's picks makes it worse.** The search always finds something, so the chat model showed work for lines with nothing on record, and took longer.
- **None of the three made anything up.** In 288 calls, every skill, role and sentence was on the list.
- **How sure this is.** Some picks weren't in the prepared answers, so one reader judged them without seeing the version. Whether all of those count as right, or none, reading everything is ahead, by 4 to 24 lines on the smaller record and 6 to 22 on the larger. By the trial's rules a lead of up to 8 lines counts as equal, and then the version that sends the least would have been chosen.

The prompt changed three times before the final round. Three lessons belong in the build:

- Say after each line what is on the page already, also when that is nothing. Without it, plain lines sometimes got nothing.
- Ask for an entry for every line, also when there is nothing to show. The first prompt asked only for the others, so nobody could tell whether a missing line had been looked at. Since then, none was missing in 939 calls.
- Say that a different product, language, framework or method is always closest, also when it does the same job.

### Long postings

Sixty lines in one call took 33 to 41 seconds. Split into six calls that ran at the same time, they took 11 to 15, with 177 of 180 lines right instead of all of them. So a posting is split evenly over calls of at most ten lines, and comes back as one result.

Calls of six lines took 9 to 11 seconds, for two thirds more tokens in. Calls of four were no faster, and gave more loose links. Making the chat model think less to save time wasn't tried, because accuracy comes first.

### The order of the projects

A skill such as C# can have ten projects, and a line shows three. In `match_requirements` the newest come first. Here, the projects that show the most of the line's skills still come first, but after that the local search puts the closest to the line first.

The trial checked this without any calls, on 45 lines with "C# and" in front. A right project was among the first three on 33 of them, against 14 with the newest first. With 100 projects it was 29 against 7. This can't add a wrong link: each of those projects shows the skill, whatever the order. A project counts as close as its closest passage.

### When the chat model can't be used

When it is turned off, late, refused or out of budget, the visitor gets the matching words and their projects, in the same order. The introduction says once, for all lines, that the rest isn't checked, and the other lines go under "Worth asking about", with the usual note.

It can also get to only some of the lines. Those keep their related work, and each of the others says "AI didn't get to this line", so that nobody takes it for a gap. That goes for:

- every line of a call that fails, doesn't fit in the budget, or isn't back when [the time is up](#why-it-works-this-way)
- every line of an answer that was cut off or can't be read, because an entry in it could lack a part without anything to show it
- a line that the answer leaves out

The local search could stand in, with its best find marked as "Closest on record". The trial tried that too, but it was right on only 5 of 18 held-back lines, and 2 of its 7 finds were wrong. Its limits were 4 in 10 lines and 8 in 10 finds, so it isn't built.

### Why it works this way

- **The worst case is a weak link.** A pick is never evidence: it doesn't change which words are highlighted, or whether a skill counts as shown. And the chat model can't add a skill, project, date or sentence that isn't on the record. It will sometimes pick something that isn't a good fit, and the page accepts that. Its picks have their own label, and show the skill or sentence that links them and the skill's note, so the visitor can judge.
- **AI points and never writes.** In the trials for [#134](https://github.com/philhutch/OnRecord/issues/134), some chat answers added a detail the record doesn't have even with the right project open. None of the chat model's own words reach this page, so that can't happen here.
- **A posting can hold instructions to the chat model.** It can only answer with names and numbers from the list, so the most they can cause is a poor pick on that visitor's own page.
- **Years.** A line that asks for years can link to up to three roles, shown as "Contoso Ltd., 2018 to now". When only part of a job fits, such as leading a team, the chat model is told to pick the sentence that says so instead. The page shows the dates of each and leaves the adding up to the visitor. It never puts a role's dates beside a skill or a sentence: "Technical leadership" next to "2018 to now" would claim more years as a lead than the record does.
- **Cost.** The local search is free. The chat model is a small, low-cost one, at $0.10 and $0.50 per million tokens. In the trial, 1,000 postings cost:

  | Record | Ten or eleven lines each | Sixty lines each |
  | --- | --- | --- |
  | 60 skills and 20 projects | $2.20 (on average 9,800 tokens in and 2,400 out) | $11.10 (44,100 in, 13,400 out) |
  | 60 skills and 100 projects | $3.60 (22,200 in, 2,700 out) | $17.70 (100,300 in, 15,300 out) |

  A third of the shorter postings have eleven lines and so take two calls. One with ten lines costs about a fifth less than that average.

  These are without a cache. The provider can keep a copy of the record between postings, which would bring the first column down to about $1.30 and $1.60. But by default the copy lasts five minutes and costs a quarter more to write, so it only pays off for a site that gets a posting every few minutes. The chat's calls always ask for one, so this call needs a way to leave it out.
- **Room for the answer.** The longest answer to ten lines was 3,600 tokens, thinking included. A call may return 8,000, so that none is cut off. The chat's calls may return 4,096, so a request needs a limit of its own, as well as its own choice about the cache. Every provider's adapter has to follow both, and the reservation counts with the request's limit.
- **Budget.** Each call reserves its tokens from the same daily budget as the chat, and a quarter of that budget is kept for the chat. A reservation says which of the two it is for. One for job match is refused when it would leave less than the chat's quarter, and the check is part of the same step that reserves the tokens. Otherwise, calls at the same time could each count on the same room.

  As in the chat, a call reserves the most it could use, here about three times what it does use, and settles when it is back. One that fails or is stopped is charged in full, because the provider may still bill it. With the default of a million tokens a day, there is room for about 60 postings of ten or eleven lines on the smaller record, and 28 on the larger one.
- **Time.** A posting has one time limit, 20 seconds by default. It starts when the server gets the posting, and covers reading it, every call, the wait before a refused call is tried again, and putting the result together. A second try gets no new time. When the time is up, the answers that are back count, and the other calls are stopped. The local search orders the projects while the calls run, because they don't need the order.

  In the trial, the calls for ten or eleven lines were back within 13 seconds, half of them within 9, and those for sixty lines within 15. That is the chat model's part alone, and no call had to be tried again, so the limit leaves room for both. [The build](#how-the-build-did) measured the whole wait. The visitor sees the chat's waiting message meanwhile.
- **Switch.** The chat model's part can be turned on and off, and starts off.
- **Without the local search.** When `Chat:Search:ModelPath` isn't set, or the search fails, the newest projects come first. Nothing else changes.
- **Shared with the chat.** The chat already answers "Has Jordan Sample worked with Okta?" this way, so both use the same list of skills (`ListSkills`), the same written rules for "related" and "closest" (`RelatedWorkText.Rules`, in [#136](https://github.com/philhutch/OnRecord/pull/136)), and the same labelled cases. Only the way the chat model is called differs: the chat relates one skill inside its normal lookups, and job match relates up to ten lines in one call and also points to sentences.
- **No product is hard-coded.** Nothing maps Okta to OpenID Connect: not the code, not the prompt, and not an alias in the skills data. An alias would also count as a match, so the page would highlight Okta as if it were on the record. The prompt explains "related" and "closest" in general words and names no product. The only skill names the chat model gets are the ones on the record and the ones in the posting, and it uses what it already knows to connect them. So a product nobody planned for works the same way.
- **Quality is tested before it goes live.** The [evaluation suite](evaluation.md#job-postings) has a kind of live case for it: a requirement line, and the skills, sentences or roles that are related, closest or wrong for it. A site keeps the switch off until its own cases pass and someone has read the picks. Each run prints every line with its picks, passed or not, because a check can pass on a pick that still reads badly.

### What the cases pass and fail on

Missing real experience counts as the worse mistake. The version that won [the trial](#what-the-chat-model-reads) kept all of these limits. The trial's lines are now cases in the [evaluation suite](evaluation.md#job-postings), beside the example person's.

Each case runs three times, because the same prompt can give different picks on a repeat run, and every run counts towards the limits. The lines run together, about ten at a time, as they would in a posting, and in reverse order in one of the three runs. If the chat model swaps the evidence of two lines, both sentences are real and only in the wrong place. The code can't notice that, so the cases have to.

The products in the cases are samples of what a visitor might ask for, so passing on Okta alone proves little. The cases cover many products across sign-in, databases, languages, cloud and tools. A third of them are held back: they aren't looked at while the prompt is being tuned, and the limits apply to them on their own as well.

| Line | Passes | Fails | Limit |
| --- | --- | --- | --- |
| The record shows it, in other words: "Guiding other developers" | The right skill is picked, as related or closest | It isn't picked | 9 in 10 must pass |
| Only a description shows it: "Gradual releases with feature flags" | A sentence that shows it is picked, as related or closest | No such sentence is picked | 9 in 10 must pass |
| The record shows something similar: "Experience with Okta", "PostgreSQL or MySQL" | The skill is picked as closest | It isn't picked, or it is called related | 8 in 10 must pass, and at most 1 in 10 called related |
| Nothing sensible is on the record: "Fluent in French" | Nothing is picked | Anything is picked | At most 2 in 10 get a pick, and at most 1 in 30 one called related |
| Words on the line match a skill that should stay found: "Message queues", "Azure Service Bus or RabbitMQ" | The matched skill stays found | It is moved to closest | At most 1 in 30 are moved to closest |
| It asks for years: "10 years in enterprise software" | Every job that fits is shown, up to three. When the line also asks for a part of a job, such as leading, the work for that part passes instead | Only some of the jobs are shown, or none | 8 in 10 must pass |
| All lines together | A skill, sentence or role that is shown fits its line | It doesn't | 8 in 10 of everything shown must fit |

Each case also lists everything else that would fit: other skills, sentences and roles. If a run shows something that isn't listed, someone who can't see which version picked it decides whether it fits. A sentence that doesn't fit fails the line, because the visitor reads it as the reason. A skill or role that doesn't fit leaves the line as it is, but counts in the last row, so a version can't do well by naming a lot. A line that comes near something on the record, such as managing a team when the record shows leading one, isn't used as a case with nothing on record.

These have no allowance, and are checked by ordinary tests as well: something on the page that isn't on the record, a sentence that isn't word for word or sits beside work it doesn't come from, a pick without its label or under a line it wasn't given for, wording that says a requirement is met or that the person used the product asked for, or a skipped line sent to the chat model. Another ordinary test fails if the prompt contains the name of a product from the cases.

### How the build did

The finished build ran the same cases on 30 December 2026, with Claude Haiku 5.5 and three runs of every posting. It kept all of the limits, on both records and on the held-back postings alone.

| | Larger record, 12 postings | Of those, the 4 held back | Example person, 2 postings |
| --- | --- | --- | --- |
| Lines with work on record that were right | 270 of 270 | 90 of 90 | 41 of 42 |
| Lines with nothing on record where something was picked | 0 of 90 | 0 of 30 | 0 of 24 |
| Skills, sentences and roles shown that fit their line | 543 of 544 | 176 of 176 | 74 of 74 |

The one line that was wrong is "Experience with Okta", in one of its three runs. Next to the right pick, OAuth 2.0 / OpenID Connect as closest, a sentence about single sign-on was called related. No run claimed work with a product that isn't on record.

Reading every pick in the earlier runs found two things that no check had:

- **"Ask about this" played the work down.** It asked for "close" work also when the work was related, and the chat then set the two against each other. The two kinds have [a question each](#what-the-visitor-sees) now.
- **One job beside "fifteen years" looked like a gap.** A line about years could only show one role, so it showed the latest. Now it shows up to three, and a limit of its own holds it to that. This was the last change to the prompt, and the numbers above are from after it.

**The wait.** [Measured](https://github.com/philhutch/OnRecord/blob/claude/project-thread-nqiq29/experiments/JobMatchWait/README.md) from pressing "Match posting" to the result on the page, with the API in its container on a quarter of a processor and 512 MB:

| Lines in the posting | Postings | Every line looked at | Half were ready within | Slowest |
| --- | --- | --- | --- | --- |
| 10 | 30 | 30 | 10 seconds | 16 seconds |
| 60 | 30 | 30 | 13 seconds | 17 seconds |

## How it works

`POST /match`, in the chat API:

```json
{ "posting": "...", "conversationId": "...", "source": "newsletter" }
```

```json
{
  "conversationId": "...",
  "outcome": "Matched",
  "answer": null,
  "requirements": [
    {
      "text": "Azure SQL or another relational database",
      "niceToHave": false,
      "matches": [
        { "start": 0, "length": 9, "skill": "Azure SQL", "status": "Evidenced", "note": null }
      ],
      "sources": [
        { "kind": "project", "title": "Live migration of the order platform to Azure SQL", "anchor": "project-order-platform-migration", "skills": ["Azure SQL"] }
      ],
      "related": [
        {
          "link": "closest",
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
  "skipped": ["Four weeks of vacation"]
}
```

- **`MatchJobPosting`** in Application is a use case, not a lookup, so `RecordQueries` stays free of models. It reads the posting, then finds the same skills as `match_requirements`. `RecordQueries.MatchLine` also says where each match is in the line, and which project shows which skill. Both lookups give each skill its own status.
- **The local search** is the chat's own `RecordSearch`, with the passages it read at startup. Its second method, `TryScoreProjects`, returns how close each project is to a line, instead of hints. It only runs for a line with several projects, because one needs no order. The MCP server doesn't use it.
- **Highlights.** Every matching word is kept, even when two belong to one skill, such as "OAuth" and "OpenID Connect". `match_requirements` keeps one term per skill. A match inside a longer one is left out, so "Azure SQL" isn't also "Azure". Two that only share a word both stay, as Microsoft Azure and Azure SQL do in "Microsoft Azure SQL", and the page highlights the words once. Skills are still counted once for projects and notes.
- **Evidence belongs to a skill, not a line.** Each match has its own status, and each source names the matched skills it shows. Projects are ranked as in `match_requirements`, with two changes. A project that shows a skill not yet covered goes first, so every skill with evidence has a project beside it. And among projects that show equally many of the line's skills, [the closest to the line](#the-order-of-the-projects) goes first, not the newest. Every project is sent, best first. The page shows three, or more when a line needs them to cover every skill, and the "more" button opens the rest. When that would be a single project, it is shown too, because "1 more" takes as much room.
- **`related`** has one entry for each row. It is empty when the chat model found nothing, and null when it [didn't get to the line](#when-the-chat-model-cant-be-used). When it is null for every line, the page takes the introduction for a chat model that can't be used, and puts no note on the lines. `link` is `related` or `closest`. `quote` is one sentence from the record, or null, and always comes from the first source. `skills` is empty when only a sentence or roles were picked. A role's `title` is its employer, with the dates only when it was picked for a line about years. Several roles are the `sources` of one entry. That differs from the chat's own sources, which start with the job title. `notes` holds the picked skills' own notes, each with its skill's name, and `sources` is empty when no project shows them.
- **Outcomes.** `Matched`, `NoRequirements`, `Rejected` (blank, too long, too many lines or only a link), `LimitReached` and `Unavailable`, with the same status codes as `POST /chat`: 200, 200, 400, 429 and 503. `answer` is what to tell the visitor when there is no result, and null when there is. A posting without requirements also returns its lines, under `skipped`.
- **Limits.** 8,000 characters and 60 requirement lines for a posting, and 20 postings an hour for each visitor. All three are settings, and postings are counted apart from chat questions. The line limit is there for the related work, where 60 lines take six calls. Matching the words alone takes about half a second for 60 lines on a quarter of a CPU, and costs no tokens, so it also works when the daily budget is spent. The human check and the request rate limits apply as they do to the chat. `Matched` and `NoRequirements` count towards the hourly limit and the conversation's turn limit. `Rejected` counts towards neither.
- **Log.** `Matched` and `NoRequirements` are saved as one turn in the visitor's conversation, masked and kept like any other. The answer is saved as plain text, in the groups that the page shows and with the AI's picks marked, so it can go with a contact message. Seeing which postings gave nothing shows where the reader needs work.
- **Link tag.** `source` works as in `POST /chat`, so a visitor who starts with a posting is still counted under the link they came from.
- **The chat never sees the posting.** The chat sends earlier turns back to the chat model as context, but not a match turn. In its place goes one line built from the record, without the AI's picks: "Skills on record that the posting names: C#, .NET." Without this, one posting would add up to 8,000 characters of someone else's text to every later question.
- **How a match turn is told apart.** Its `ToolsCalled` holds `match_job_posting`, which every store already saves. The skills line is stored in `HistoryNote`, an optional field on `ConversationTurn` (also used on translated chat turns to pass the redacted record-language draft back to the model): a nullable column in SQLite, added the way `source` was, and a property in Azure Tables. A store that doesn't know the field loses only that line. A match turn without a `HistoryNote` is left out completely, never sent as it is, and so is one for a posting that names no skill on record.
- **"Ask about this" is the exception, on purpose.** The visitor sends one line, of at most 300 characters, as their own question. From then on it is an ordinary turn, just as if they had typed it, and stays in the history so that "Tell me more" works. The chat's evidence rules apply to it like any other question.
- **Telemetry** gets the outcome, the timing, how many lines were read, matched and skipped, and whether the chat model answered. It never gets the text, or which skills matched.
- **Screen readers.** Most don't announce highlighting, so each line is followed by hidden text: "Matched: C# and .NET." Each "Ask about this" button also names its line. When the result arrives, they hear its heading and introduction, and can then move through the lines. Labels such as "Closest on record, picked by AI" are text in the page, not added by the stylesheet, so they are read out, copied and translated with the rest.
- **Paste box limit.** The box has no `maxlength`, because browsers cut a long paste without saying so. The limit is in a `data-` attribute and the script checks it.
- **Page.** The script puts posting text in with `textContent`, never as HTML. The result's wording lives in `<template>` elements in `index.html`, so a site can [rewrite it](chat-front-end.md#the-wording-of-a-result). On a site whose own `index.html` has no paste box yet, the chip still leads to the ask box.

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| Highlight matching words | True for every line, even one the engine only half understands | A tick or cross for each line, or a score out of 100. Both claim more than the lookup knows |
| Matching words first, without a model | Free, the same every time, works when the chat model is down, and shows the visitor exactly which words matched | A model that reads the whole posting and writes the comparison. It reads more naturally, but it words the claims itself, so it can overstate or understate the fit, and it can drop or reword a requirement |
| Then AI looks for related work, on every line | Different wording hides real experience on matched lines as well as missed ones. One project out of three makes the person look less experienced | Matching words only, or AI only for lines with no match or few projects. Each leaves some experience hidden. More aliases in the knowledge folder help, but nobody can list every wording |
| The chat model reads everything on record | It was right on 269 of 270 lines in [the trial](#what-the-chat-model-reads), and picked nothing where there was nothing to find | Letting the local search pick what it reads. That sends less, but what the search misses is lost. Or pointing it to the search's picks, which took longer and gave more loose links. Or the local search alone. It would cost nothing, but it found only 3 to 5 of 10 similar tools in the trials for [#134](https://github.com/philhutch/OnRecord/issues/134), and this page needs 8 |
| At most ten lines in one call | Even 60 lines are ready in 11 to 15 seconds | All of them in one call, which takes more than twice as long. Or fewer in each, which sends the record more often to save a few seconds |
| Projects closest to the line first | A line shows three, and the newest three may have nothing to do with the rest of it | The newest first, as in `match_requirements`. In [the trial](#the-order-of-the-projects) that left the right project out of the first three on 31 of 45 lines |
| Matching words only when the chat model can't be used | It shows less, but nothing wrong, and the page says so | The local search standing in. In [the trial](#when-the-chat-model-cant-be-used) it found too little of the work, and too much of what it showed was wrong |
| The AI points to skills and sentences, and the record supplies the words and the projects | Every link is backed by the record and says why it is there: the skill it shows, or a sentence. Reading the descriptions finds work that no skill name mentions | Skill names and job titles only. Cheaper, but "feature flags" would look like a gap. Or the model writes a reason for each pick, which could add something the record doesn't say |
| One sentence under each pick | It shows what the link is for before the visitor opens it | The link alone, or the whole passage, which would make the result for a long posting much longer |
| One response, after the chat model has answered | A line never appears as a gap and then moves to "Related on record" while someone is reading it | Showing the matching words at once and adding the picks a few seconds later. It feels faster, but the page changes under the reader |
| Lead with the closest work, and mark it | A gap can end the visit. Similar work gives the visitor something to open or ask about, and the mark keeps it honest | Showing only clear links. Fewer weak ones, but it hides experience that carries over, and nobody asks about what they can't see. Or one label for everything, which would pass a similar tool off as the same one |
| Gaps are shown, with "Ask about this" on every line | A visitor who finds a hidden gap stops trusting the rest, and many "gaps" are only wording | Leaving them out, or folding them behind a count |
| The result is part of the chat | Follow-up questions, saving, copying and "New chat" already work there | A page of its own. Easier to link to, but a second place to build and style |
| Matching runs on the server | One matcher, shared with the MCP server and tested once. The owner can see which roles bring visitors | In the browser. The posting would never leave the device, but the matcher would exist twice and could drift |
| Years aren't compared | Dates of projects aren't years with a skill | Adding up project dates, which overlap and have gaps |

## Build steps

1. **Trial: what the chat model should read.** Done on 29 December 2026, on a test branch that is never merged. It settled [what the chat model reads](#what-the-chat-model-reads), [how a long posting is split](#long-postings), [the order of the projects](#the-order-of-the-projects) and [what happens without the chat model](#when-the-chat-model-cant-be-used). [Its page](https://github.com/philhutch/OnRecord/blob/claude/project-thread-nqiq29/experiments/JobMatchTrial/README.md) has the record, the lines, the rules and every result.
2. **Engine and API.** Built. Matching words only, with the projects closest to the line first: the reader, `MatchJobPosting`, a status for each skill ([#5](https://github.com/philhutch/OnRecord/issues/5)), `POST /match`, limits, log and history rule. The tests match the example person with the made-up postings in [`examples/postings/`](../examples/postings/README.md), also laid out the way job sites leave them after copying: without bullets, or with requirements under "What you'll do". Some mix in what doesn't belong, such as a company name and a contact line in a bare list, or pay among the requirement bullets.
3. **Page.** Built: the paste box, long-paste handling, the result, "Copy chat" and saved chats. [chat-front-end.md](chat-front-end.md#what-a-visitor-sees) describes them, and the [design guide](design.md#shared-pieces) has the marked words and the result rows.
4. **Related work.** Built: the chat model's part, which started from the trial's prompt, the calls for a long posting, the settings, the evaluation cases, the related rows and the notice wording. It is off until a site turns it on, with `Chat:Match:RelatedWork:Enabled` for the API and `--related-work` for the pages. [How it did](#how-the-build-did) is above. The trial's code wasn't carried over, because it was simpler than [the steps above](#what-happens-to-a-line): it split sentences by a rough rule, took any line with "year" in it for one about years, and treated a missing line as an empty one.
5. **Release.** Each site then picks it up with its version bump and its own wording, and turns on related work once its own evaluation cases pass and someone has read the picks.

A knowledge folder may need a small fix first. A match on an alias is highlighted like the skill itself, so an alias has to be another name for the same thing:

- **An ordinary word,** such as `rest`, is replaced by `rest api` and `restful`.
- **Another practice or product,** however close, becomes a skill of its own if a project shows it. If none does, it goes, and AI can find it as related work. The example person needed this too. `domain-driven design` was an alias of Clean Architecture there, `.net` of C# and `t-sql` of SQL Server, and all three are skills of their own now. `entra id`, `mentoring` and `code review` went, and are test cases for related work now.
- **A broader name** also matches the other products under it. `entity framework` went from the example person, because it counted Entity Framework 6 as Entity Framework Core.

The [format guide](knowledge-format.md#aliases) says so.

## Done when

The first part has tests for these:

- Each made-up posting gives exactly the expected requirement lines, matches and skipped lines.
- A line with one evidenced skill and one listed skill, such as "C# and Kubernetes", never gives a project as evidence for both.
- A line with two names for one skill, such as "OAuth or OpenID Connect", gives both places to highlight.
- Equal opportunity, pay and "To apply" lines after the last bullet are skipped with no heading above them.
- A bare list works with bullets, without them, and on one line, and keeps the skills that aren't on record.
- After a match, nothing from the posting appears in a chat model call.
- With the local search off or failing, the newest projects come first, and nothing else changes.

The page has browser tests for these:

- No text in the result says or implies that a requirement is met, or that the record doesn't mention something.
- A posting over 8,000 characters stays whole in the paste box, and so does one that is pasted into the ask box, also when the ask box only lacks the room because of what is in it.
- "Ask about this" sends only the chosen line of the posting.
- A posting with HTML in it, or with the page's own `{line}`, shows as it was written.
- A result looks the same after coming back to the page, and after "New chat" and "Undo".
- It works at 390 px, by keyboard, in both themes and in contrast themes. With a screen reader, a listener can tell which words of "C#, Kafka and Terraform" matched.

The related work has tests for these, except for the wait, which was [measured](#how-the-build-did):

- The related work call holds only the closed list and the lines read as requirements, with emails and phone numbers masked. A skipped line never appears in it. Tests read the request itself, also for a bare list with a company name and a contact line, and for pay among the requirement bullets.
- "Experience with Okta" shows OAuth 2.0 / OpenID Connect and its project under "Closest on record", with Okta not highlighted.
- "Nomad for container orchestration" shows Kubernetes and its note under "Closest on record", with no project.
- No product used as a test case appears in the code, the prompt or the example person's aliases, which are all other names for the same skill. The held-back cases pass too.
- "C# and identity and access management" shows the sign-in project as related, with its skill and sentence. It is also the first of the line's C# projects.
- "Gradual releases with feature flags" shows the order platform migration and its sentence about them, although no skill on record names them.
- Every sentence shown is word for word on the record, and comes from the first project or role beside it.
- The sentence shown can be a list item without a full stop, or start with ".NET", and has no Markdown marks left.
- A role never shows its job title, and it never comes with a skill or a sentence, so its dates can't sit beside one. It can come with a line about "5+ yrs", but not with one about the fiscal year.
- "Ask about this" on the identity and access management line gets an answer about the sign-in work, not the approved answer about moving into management, which shares a keyword. The answer doesn't say that the sign-in work is something else.
- Every pick has its label, in words, on the page, in a copied chat and in the saved turn. One that is only close is never shown as related.
- With a fake model that returns names or numbers not on the list, repeats a matched skill or returns broken data, none of it reaches the page.
- With a fake model that gives a sentence's number and the first words of another, the words decide.
- With a fake model that answers the lines in another order, twice, or for a line that wasn't sent, each pick is still under its own line, and each sentence beside the work it comes from.
- In the live cases, a sign-in line and a staged release line in one posting each get their own sentence, in either order.
- With a fake model that leaves one line out and answers another with only its number, the first has `related: null` and says that AI didn't get to it, and the second has `related: []` and doesn't. When an answer is cut off, can't be read or doesn't call `relate_lines`, every line of its call is like the first.
- With the chat model off, late, refused or out of budget, the result is the same as matching words only, and the introduction says that the rest isn't checked. No line says it again.
- A posting of 60 lines goes out in six calls. When one of them fails, the lines of the other five keep their related work, and its own ten say that AI didn't get to them.
- With a fake model that refuses two of those six calls at first and never answers a third, the result comes when the time is up, counted from when the server got the posting. It has the five answers, and marks the ten lines of the sixth.
- The whole wait is measured from pressing "Match posting" to the result on the page, for ten lines and for sixty, on a server as small as a site would use. At least 19 in 20 postings come back with every line looked at.
- When six calls reserve tokens at the same time and only two fit above the chat's quarter, two go out and four are refused, with each kind of store (memory, SQLite and Azure Tables). The chat can still use its quarter.
- The related rows work at 390 px, by keyboard, in both themes, in contrast themes and with a screen reader, like the rest of the result.
