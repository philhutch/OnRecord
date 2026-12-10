# Static build step

`OnRecord.SiteBuilder` turns a knowledge folder into the parts of a site that need no server: the resume page and the overview card. They load fast, can be indexed, work without JavaScript, and keep working when the chat API is down. Design and reasons: [web-front-end.md](web-front-end.md). Tracking issue: #29.

## Run it

```
dotnet run --project src/OnRecord.SiteBuilder -- --knowledge examples/jordan-sample --out site
```

It loads the folder with `FileKnowledgeStore`, so a folder that doesn't validate stops the build (exit code 1) and nothing is written. A bad option or template stops it with exit code 2.

| Output | What it is |
| --- | --- |
| `resume/index.html` | The resume page, served at `/resume/`. It prints to PDF ("Print / Save as PDF", or the browser's print), so there is no separately kept PDF to drift from the record. |
| `overview.json` | The overview card's data: the same JSON as the `get_overview` lookup. |
| `overview.html` | The overview card as a plain HTML fragment, for the landing page to include as is. Highlights link to their project on the resume page. |
| `assets/onrecord.css`, `assets/resume.js` | The stylesheet (resume page and overview card) and the print button script. |
| the profile photo | At the same path it has in the knowledge folder, such as `images/jordan-placeholder.png`. |

Nothing else from the knowledge folder is copied. The output folder can't be the knowledge folder or inside it. Existing files with the same names are replaced; other files in the output folder are left alone.

## What the pages show

Everything comes from `RecordQueries`, so the pages say what the chat and MCP server say.

- **Resume page:** name, headline, location, work setup, availability, email and links, the contact note, summary and target roles; each role (newest first) with its period, location, summary and projects (title, period, summary, skills); skills by category with their notes; education; and the date the record was last updated. Project stories stay in the chat, so the page reads like a resume, not a portfolio.
- **Overview card:** name, headline, location, work setup, availability, summary, photo, highlighted projects, core skills and a one-line role history.
- **Anchors:** each role is `#role-{id}` and each project `#project-{id}`, so chat answers and citations can link to them.

## Make it your own

Behaviour and look are separate (see "Behaviour separate from look" in [web-front-end.md](web-front-end.md)).

- **Hide or restyle a part with CSS only.** Fields carry `data-field` attributes (`name`, `headline`, `location`, `workSetup`, `availability`, `contact`, `contactNote`, `targetRoles`, `summary`, `highlights`, `coreSkills`, `roles`), so a site can, for example, leave availability off the card: `.onrecord-overview [data-field="availability"] { display: none; }`. Separators in one-line groups (location, work setup and availability; dates and place; email and links) follow the visible fields, so hiding any of them, the first included, leaves no stray " · ". Colours, fonts, spacing and radius are CSS custom properties at the top of `onrecord.css`.
- **Replace a template.** Pass `--templates <folder>`. A file there named `resume.html`, `onrecord.css` or `resume.js` replaces the default; any file left out keeps the default. To start from the defaults, run `--export-templates <folder>` (it never overwrites a file).

The page template `resume.html` takes these placeholders. Anything else in `{{ }}` fails the build, so a typo never reaches visitors.

| Placeholder | Value |
| --- | --- |
| `{{root}}` | The path from the page to the site root (`../`), for links to `assets/` and the chat. |
| `{{name}}`, `{{headline}}` | From `profile.yaml`, HTML-encoded. |
| `{{content}}` | The resume itself. |

Text from the knowledge folder is always HTML-encoded, and the markup has no inline styles or scripts, so a strict Content Security Policy (`script-src 'self'`) works.

## Deploying

A site's deploy workflow runs the build against its own knowledge folder and templates with a pinned OnRecord release, then publishes the output folder with the chat front end (#30).
