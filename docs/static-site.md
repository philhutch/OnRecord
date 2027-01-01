# Static build step

`OnRecord.SiteBuilder` turns a knowledge folder into the parts of a site that need no server: the landing page with the chat, the resume page and the overview card. They load fast, can be indexed, work without JavaScript, and keep working when the chat API is down. Design and reasons: [web-front-end.md](web-front-end.md). Tracking issue: [#29](https://github.com/philhutch/OnRecord/issues/29).

## Run it

```
dotnet run --project src/OnRecord.SiteBuilder -- --knowledge examples/jordan-sample --out site
```

It loads the folder with `FileKnowledgeStore`, so a folder that doesn't validate stops the build (exit code 1) and nothing is written. A bad option or template stops it with exit code 2.

| Output | What it is |
| --- | --- |
| `index.html` | The chat-first landing page, with the overview card in the page for search engines and visitors without JavaScript. The chat itself is described in [chat-front-end.md](chat-front-end.md). |
| `resume/index.html` | The resume page, served at `/resume/`. It prints to PDF ("Print / Save as PDF", or the browser's print), so there is no separately kept PDF to drift from the record. |
| `overview.json` | The overview card's data: the same JSON as the `get_overview` lookup. |
| `overview.html` | The overview card as a plain HTML fragment, for the landing page to include as is. Highlights link to their project on the resume page. |
| `assets/onrecord.css`, `assets/chat.js`, `assets/resume.js` | The stylesheet (all pages), the chat and theme script, and the print button script. |
| `assets/site.css` | The site's own stylesheet, only when its templates folder has one (see "Make it your own"). |
| the profile photo | At the same path it has in the knowledge folder, such as `images/jordan-placeholder.png`. |
| `{slug}/index.html` | Each of the site's own extra pages, such as an About page (see "Make it your own"). |

Nothing else from the knowledge folder is copied. The output folder can't be the knowledge folder or inside it. Existing files with the same names are replaced; other files in the output folder are left alone.

## What the pages show

Everything comes from `RecordQueries`, so the pages say what the chat and MCP server say.

- **Resume page:** name, headline, location, work setup, availability, email and links, the contact note, summary and target roles; each role (newest first) with its period, location, summary and projects (title, period, summary, skills); skills by category with their notes; education; and the date the record was last updated. Project stories stay in the chat, so the page reads like a resume, not a portfolio.
- **Overview card:** name, headline, location, work setup, availability, summary, photo, highlighted projects, core skills and a one-line role history.
- **Anchors:** each role is `#role-{id}` and each project `#project-{id}`, so chat answers and citations can link to them.

## Make it your own

Behaviour and look are separate (see "Behaviour separate from look" in [web-front-end.md](web-front-end.md)).

- **Hide or restyle a part with CSS only.** Fields carry `data-field` attributes (`name`, `headline`, `location`, `workSetup`, `availability`, `contact`, `contactNote`, `targetRoles`, `summary`, `highlights`, `coreSkills`, `roles`), so a site can, for example, leave availability off the card: `.onrecord-overview [data-field="availability"] { display: none; }`. Separators in one-line groups (location, work setup and availability; dates and place; email and links) follow the visible fields, so hiding any of them, the first included, leaves no stray " · ". Colours, fonts, spacing and radius are CSS custom properties at the top of `onrecord.css`.
- **Add your own stylesheet.** Put a `site.css` in your templates folder (`--templates <folder>`). It is written to `assets/site.css` and both pages link it after `onrecord.css`, through the `{{siteStylesheet}}` placeholder, so it can hide or restyle parts without copying the whole default stylesheet. Without one, nothing is linked.
- **Replace a template.** Pass `--templates <folder>`. A file there named `header.html`, `index.html`, `resume.html`, `connect.html`, `onrecord.css`, `chat.js` or `resume.js` replaces the default; any file left out keeps the default. To start from the defaults, run `--export-templates <folder>` (it never overwrites a file). Sites that keep their own `index.html` or `resume.html` should include `<meta name="color-scheme" content="light dark">` in `<head>` so the browser applies the right canvas scheme before `onrecord.css` loads.

- **Change the top bar.** Every page shows the same bar through its `{{header}}` placeholder: the name, the links, "New chat" and the theme toggle. To add a link or rename one, put your own `header.html` in the templates folder; it then applies to the chat, the resume and your own pages. For example, Jordan's site could add `<a href="{{root}}about/" data-nav="about">About</a>` after the resume link. `data-nav` names the page a link goes to: `index` for the landing page with the chat, `resume`, or an extra page's name. The build adds `aria-current="page"` to the link of the page it is writing, so write the attribute exactly as `data-nav="about"`. The links fit on one row from 860 px with a 20-letter name, five short links and "New chat"; narrower than that they are a menu. With more or longer links the row scrolls sideways.
- **Add your own pages.** Put an HTML template in a `pages/` folder inside your templates folder. `pages/about.html` is written to `about/index.html`, so it is served at `/about/`. The name is lowercase letters, digits and hyphens, and can't be `index`, `resume`, `assets` or `overview`. The copy is the site's own, written in the template; facts about the person still come from the knowledge folder through the placeholders below. For example, Jordan's site could add `pages/about.html` explaining how the chat answers questions, and link it from its own `header.html`. Put `{{header}}` where the top bar goes.
- **Tell visitors about your MCP server.** Build with `--mcp-url https://mcp.example.com/mcp` and every page gets a quiet "Connect via MCP" link that opens a guide ([web-front-end.md](web-front-end.md#connect-via-mcp)). Without the option, the pages don't mention MCP. A site with its own `index.html`, `resume.html` or extra pages adds `{{connect}}` near the end of the body, and inside the `data-chat` element on the landing page, so the link makes way for a chat. To change the words or the tools it covers, put your own `connect.html` in the templates folder.

The page templates take these placeholders. Anything else in `{{ }}` fails the build, so a typo never reaches visitors.

`resume.html`:

| Placeholder | Value |
| --- | --- |
| `{{root}}` | The path from the page to the site root (`../`), for links to `assets/` and the chat. |
| `{{name}}`, `{{headline}}` | From `profile.yaml`, HTML-encoded. |
| `{{siteStylesheet}}` | The `link` element for the site's own `site.css`, or nothing. |
| `{{header}}` | The top bar, from `header.html`. |
| `{{connect}}` | The "Connect via MCP" link and guide, from `connect.html`, or nothing without `--mcp-url`. |
| `{{content}}` | The whole resume. |
| `{{resumeHeader}}`, `{{resumeBody}}` | The same resume in two parts, the name and contact details and the rest, to put something between or beside them, as the default does with the print button. |

`index.html`:

| Placeholder | Value |
| --- | --- |
| `{{root}}` | `./`, for links to `assets/` and `resume/`. |
| `{{name}}`, `{{headline}}`, `{{location}}`, `{{workSetup}}`, `{{availability}}`, `{{email}}` | From `profile.yaml`, HTML-encoded. |
| `{{siteStylesheet}}` | The `link` element for the site's own `site.css`, or nothing. |
| `{{header}}` | The top bar, from `header.html`. |
| `{{connect}}` | The "Connect via MCP" link and guide, from `connect.html`, or nothing without `--mcp-url`. |
| `{{photo}}` | The photo's `img` element, or nothing. |
| `{{profileLinks}}` | The profile's web links as `a` elements. |
| `{{overview}}` | The overview card, the same as `overview.html`. |
| `{{apiBase}}`, `{{chatDays}}`, `{{logDays}}`, `{{maxQuestionLength}}`, `{{maxPostingLength}}` | The chat settings below, as numbers or the address, for the script, the text areas or your own copy. |
| `{{relatedWork}}` | `on` or `off`: whether AI looks for work related to a job posting. The script keeps the notice that fits. |
| `{{chatKept}}`, `{{logKept}}` | For the notices: "for 7 days" (or "until you close this tab") and "for 90 days". |

A word in single braces, such as `{line}`, isn't a placeholder of the build. The chat script fills those in for each pasted job posting ([chat-front-end.md](chat-front-end.md#the-wording-of-a-result)).

`header.html`, filled once for each page:

| Placeholder | Value |
| --- | --- |
| `{{root}}` | The path from the page to the site root: `./` on the landing page, `../` on the others. |
| `{{name}}`, `{{headline}}`, `{{location}}`, `{{email}}` | From `profile.yaml`, HTML-encoded. |
| `{{profileLinks}}` | The profile's web links as `a` elements. |

`connect.html`, used only with `--mcp-url`:

| Placeholder | Value |
| --- | --- |
| `{{mcpUrl}}` | The address from `--mcp-url`. |
| `{{mcpName}}` | A name for the server in a visitor's settings: the address's host with hyphens, such as `mcp-example-com`. |
| `{{name}}`, `{{email}}` | From `profile.yaml`, HTML-encoded. |

Extra pages (`pages/{slug}.html`):

| Placeholder | Value |
| --- | --- |
| `{{root}}` | `../`, for links to `assets/`, the chat and `resume/`. |
| `{{name}}`, `{{headline}}`, `{{location}}`, `{{email}}` | From `profile.yaml`, HTML-encoded. |
| `{{siteStylesheet}}` | The `link` element for the site's own `site.css`, or nothing. |
| `{{header}}` | The top bar, from `header.html`. |
| `{{profileLinks}}` | The profile's web links as `a` elements. |
| `{{connect}}` | The "Connect via MCP" link and guide, from `connect.html`, or nothing without `--mcp-url`. |
| `{{lastUpdated}}` | The record's `lastUpdated` date, such as "27 November 2026". |

The chat settings are build options: `--api-base`, `--chat-days`, `--log-days`, `--max-question-length`, `--max-posting-length` and `--related-work` (see [chat-front-end.md](chat-front-end.md#settings)).

Text from the knowledge folder is always HTML-encoded, and the markup has no inline styles or scripts, so a strict Content Security Policy (`script-src 'self'`) works.

## Deploying

A site's deploy workflow runs the build against its own knowledge folder, templates and chat settings with a pinned OnRecord release, then publishes the output folder to any static host. The chat API runs separately; see "Hosting the pages and the API on different origins" in [chat-front-end.md](chat-front-end.md).
