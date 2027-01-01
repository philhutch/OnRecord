# Web front end design

How a visitor uses an OnRecord site, and why it is built this way. Written with the made-up example person in `examples/jordan-sample/`. Each site restyles it and writes its own copy in its private site repository.

Tracking issue: [#31](https://github.com/philhutch/OnRecord/issues/31). The built reference front end, its settings and hooks: [chat-front-end.md](chat-front-end.md). Matching a job posting: [job-match.md](job-match.md). The look and style rules: [design.md](design.md).

## Who it's for

Mostly recruiters and hiring managers. They arrive from a link on a resume or a professional profile, often with a job posting open in another tab. They give the page seconds, not minutes, and many are on a phone.

## Visitor journey

1. **Land.** A chat-first page, like opening a new chat: the person's name, one line (headline, location, availability), a large ask box and four starter chips, one of them "Match [name] to my job posting". The ask box is a two-row text area that grows, so the placeholder wraps on phones and a longer question stays readable before sending. The top bar links to the resume, the profile and Contact, with "New chat" once a chat has started.
2. **Get the overview.** The first chip, "Give me the quick overview", shows a cued-up overview card (below). Follow-up chips sit under it.
3. **Ask or tap.** A typed question or a pasted job requirement gets a short answer (two or three sentences, one concrete example), one follow-up offer and two or three tap-to-ask suggestions from `POST /chat`. Under the answer, small source links point to the resume sections it came from ([#35](https://github.com/philhutch/OnRecord/issues/35)): "Has Jordan worked with Azure SQL?" links to "Live migration of the order platform to Azure SQL" on `/resume`.
4. **Small talk.** "Hi", "thanks", "bye" and similar get approved replies, matched exactly and never sent to the model ([#27](https://github.com/philhutch/OnRecord/issues/27)). They are still added to the conversation log, so "Include this chat" sends the whole thread. `POST /chat` marks them with the outcome `SmallTalk`, and the page shows its starter chips under each one, including after "Bye", so a visitor who is only testing the chat always has a next step. The replies live in `policy.yaml` (`smallTalk`); the starter chips stay in the site's own copy, so they are written in one place.
5. **Edges.** When the record is silent, the "not on record" reply points to Contact. When the rate limit is hit (429) or the model is down (503), the chat says so plainly and keeps what the visitor typed; the overview card, resume page and contact form still work.
6. **Contact.** A short form (name, email, message, "Include this chat" ticked by default) sends to the site owner only ([#17](https://github.com/philhutch/OnRecord/issues/17)).
7. **Come back.** The chat stays in the visitor's browser for a set number of days (default 7), so closing the tab by mistake doesn't lose their place. "New chat", in the top bar once a chat has started, clears it, and "Undo" brings it back.

## Mockups

Standalone HTML and screenshots are in [`design/web-front-end/`](design/web-front-end/).

| Landing | After "Give me the quick overview" |
| --- | --- |
| ![Chat-first landing, desktop](design/web-front-end/chat-first-landing-desktop.png) | ![Overview card, desktop](design/web-front-end/chat-first-overview-desktop.png) |
| ![Chat-first landing, phone](design/web-front-end/chat-first-landing-phone.png) | ![Overview card, phone](design/web-front-end/chat-first-overview-phone.png) |

### Shared top bar

One bar on every page that stays in view while the page scrolls ([#126](https://github.com/philhutch/OnRecord/issues/126)). On phones the built version puts the print button under the resume's header, not above it. [`design/top-bar/top-bar.html`](design/top-bar/top-bar.html) is the long chat as a page to scroll and resize.

![Before, each page had a different bar; the new design uses the same one on the chat, the resume and an About page](design/top-bar/pages.png)

![Partway down a long chat, the bar with the page links and "New chat" stays in view, on a wide window and a phone](design/top-bar/long-chat.png)

![On a phone: the menu open, "Chat cleared. Undo" after New chat, the resume, and the dark theme](design/top-bar/phone.png)

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| Chat-first landing | The chat is what makes the site more than a PDF resume. A blank, familiar chat layout invites a question. | The classic resume page with a chat section under the header. Easier to skim, but the chat reads as an add-on. |
| Overview card built from the knowledge folder ([#28](https://github.com/philhutch/OnRecord/issues/28), [#29](https://github.com/philhutch/OnRecord/issues/29)) | Instant, no model cost, doesn't count against the visitor's rate limit, always the same approved facts, works when the chat is down. Updated by editing the knowledge folder, not a prompt. | A model-written overview: reads more naturally, but varies per visitor and spends the rate limit on the most common question. |
| `/resume` page generated from the knowledge folder, printed to PDF ([#29](https://github.com/philhutch/OnRecord/issues/29), [static-site.md](static-site.md)) | One source of truth, so no drift. No separately kept file that might carry private details (a phone number) or document metadata (author, edit history, file paths). Indexable, and works without JavaScript. | Linking a hand-made PDF. |
| Approved small-talk replies ([#27](https://github.com/philhutch/OnRecord/issues/27)) | A strict evidence check otherwise answers "hi" with "not on record", a poor first impression. Exact matching keeps them outside the model and the evidence rules. | Letting the model answer greetings, which weakens the evidence gate. |
| Overview highlights chosen in `profile.yaml`, falling back to the newest projects ([#28](https://github.com/philhutch/OnRecord/issues/28)) | The person knows which work best represents them, and the newest work is a fair default when they haven't chosen. Core skills work the same way, falling back to the skills shown by the most projects. | Always the newest projects, which can bury the strongest work; or ranking by number of skills, which favours long lists over impact. |
| Small talk doesn't count against the question limits ([#27](https://github.com/philhutch/OnRecord/issues/27)) | It never reaches the model, so it costs nothing, and a greeting still works when the limit is reached or the model is down. The conversation's turn limit and the host's request rate limit ([#41](https://github.com/philhutch/OnRecord/issues/41)) still apply. | Counting it like a question, which spends a visitor's limit on "thanks". |
| `SmallTalk` outcome instead of returning starter questions from the API ([#27](https://github.com/philhutch/OnRecord/issues/27)) | The starter chips include in-page actions (the overview card, job match) that aren't chat questions, and they are the site's copy. The page already has them, so it shows the same chips again. | Listing starters in the knowledge folder and returning them as suggestions, which keeps two copies of the chips and can't say which chip is an in-page action. |
| Sources are only resume roles and projects, picked without a model ([#35](https://github.com/philhutch/OnRecord/issues/35)) | Every source links to a section the visitor can read on the public resume page, so a citation never shows an internal id or a record the site doesn't publish. A project looked up on its own is a source when the answer names it or draws on it; one that came back in a list (skill evidence, a job match, the role history) is a source only when the answer names it, so a list of ten projects doesn't cite all ten. A name can be reworded: at least half the title's words, side by side, or spread over an answer in which one sentence fits that project better than any other ([#149](https://github.com/philhutch/OnRecord/issues/149)). A role is left out when one of its projects is cited. FAQ replies, declined topics and the profile have no resume section, so they get no sources. | Citing every record any lookup returned (noisy, and lists cite records the answer never mentions); asking the model which records it used (not deterministic, and it can name records it never looked up). |
| Contact form sends to the owner only ([#17](https://github.com/philhutch/OnRecord/issues/17)) | A form that emails any typed address can be abused to send mail to other people. The visitor gets an on-screen confirmation and "Copy chat". | Emailing the visitor a copy. |
| Contact form spam checks without third-party scripts ([#17](https://github.com/philhutch/OnRecord/issues/17)) | A hidden trap field, a minimum time before sending, and the per-visitor rate limit stop simple bots with nothing loaded from another company. The check sits behind a port so a site can add more. | Self-hosted proof-of-work (ALTCHA) as the next step if spam gets through; hosted checks (Cloudflare Turnstile, Friendly Captcha, hCaptcha, reCAPTCHA) load another company's script. |
| "Include this chat" ticked by default | The owner sees the conversation that led to the message, and the visitor can see and untick it. | Always attaching it silently. |
| Job postings go to a separate job-match flow ([#33](https://github.com/philhutch/OnRecord/issues/33)), not the chat | Matching a posting is a different job from chatting. A structured, requirement-by-requirement match is cheaper, keeps a long block of untrusted text out of the chat prompt, has its own length and rate limits, and is easier for a recruiter to scan. | Raising the chat question limit to 3,000 to 4,000 characters so postings are pasted into the chat. |
| Chat kept in the browser for 7 days, with "New chat" ([#30](https://github.com/philhutch/OnRecord/issues/30)) | A visitor who closes the tab by mistake keeps their place. The limit and the button stop it lingering on a shared computer. The notice says so. | Only until the tab closes (safer on shared computers, but loses work), or forever. |

## Notice

Under the ask box: an AI assistant that answers only from the person's public record and can be wrong; what visitors type is kept for the site's log period with emails and phone numbers masked; the chat stays in this browser for the set number of days. The site sets the exact wording and periods.

## Quality bar

- Works at 390 px wide; touch targets at least 44 px; the ask box stays reachable on phones.
- Keyboard and screen-reader friendly: labelled input, a live region for new answers, visible focus.
- Text contrast at least 4.5:1, in light and dark themes.
- No third-party scripts, trackers or fonts.
- A loading state while waiting; errors never lose what the visitor typed.
- In-page actions (chips, "New chat", "Copy chat") are `<button type="button">`; only navigation (the top bar's links, sources) is `<a>`.
- Colours come from CSS custom properties, so the dark theme swaps the accent for a lighter one that keeps 4.5:1.

## Behaviour separate from look

A site must be able to change its style and layout without touching code.

- **Behaviour** (sending questions, chips, saved chat, contact form, job match) lives in one script that finds elements by `data-` attributes, never by class names, tag order or position.
- **Markup** is plain semantic HTML templates (landing, thread, overview card, contact form) that a site can copy and rearrange, as long as the `data-` hooks stay.
- **Look** lives only in CSS: a small set of custom properties (colours, fonts, spacing, radius) plus a default stylesheet. A site restyles by overriding the properties or replacing the stylesheet.
- No inline styles or styling from the script. The contact form's validation and states are shown with attributes (`aria-invalid`, `data-state`) that CSS styles.
- The default look is deliberately simple: system fonts, one accent colour, light and dark.

## Profile photo

An optional photo of the person sits next to their name on the landing page, the overview card and the resume page. It is set in the knowledge folder (`profile.yaml` `photo`: an image path inside the folder and alt text), so the build step ([#29](https://github.com/philhutch/OnRecord/issues/29)) and the overview lookup ([#28](https://github.com/philhutch/OnRecord/issues/28)) pick it up. With no photo set, the layout simply leaves it out.

## Interaction details

- **Job-posting chip** is handled in the page, like the overview chip, with no call to `POST /chat`. It opens a paste box for the job-match flow ([#33](https://github.com/philhutch/OnRecord/issues/33)), which takes a whole posting and shows one row per requirement: found on record with the projects that show it, listed without a project, or worth asking about. On a site that turns it on, AI also points to related work on record ([job-match.md](job-match.md)). A posting that is pasted into the ask box by mistake opens there too.
- **Ask box:** grows up to a maximum height, then scrolls. Enter sends and Shift+Enter adds a line on desktop. The send button sits at the bottom right. A character counter appears near the question length limit (`Chat:MaxQuestionLength`, 1,000 by default). Chat questions stay short on purpose: long postings go to job match instead.
- **Waiting:** answers are not streamed and can take several seconds, so show the question at the top of the window at once, with "Checking [name]'s record…" where the answer will appear, and disable sending until the answer arrives, which also prevents double sends. The answer replaces the waiting message without scrolling the page.
- **Motion:** short fades and movements that show what changed, never ones that make a visitor wait (no letter-by-letter typing). Off when the device asks for reduced motion. CSS and the browser's own `element.animate()` cover it, so there is no animation library: it would be the page's first third-party script. Page changes use the browser's own cross-page view transitions, from the stylesheet, rather than a script that loads pages in place: every page keeps its own address and works without JavaScript.
- **Contact form** opens as an in-page dialog over the chat, so the visitor keeps their place and can review the thread. "Include this chat" only appears once there has been at least one real chat turn (the overview card alone creates no conversation on the server).
- **Resume page** has the top bar, whose "Chat" link restores the saved chat, and "Print / Save as PDF" beside the resume's header (under it on phones). Neither prints.
- **Light and dark:** on first visit the page follows the device setting (`prefers-color-scheme`). A toggle in the top bar switches it; the choice is stored in the browser and applied before the page paints, so there is no flash of the wrong theme. The toggle sets a `data-theme` attribute that the CSS custom properties key off.
- **Top bar:** one template (`header.html`) for every page, so the name, links and theme toggle never move and the copies can't drift apart. It is one row, 57 px high, and stays in view, so "New chat" and the links are in reach anywhere in a long chat. A bar that hides on scrolling down would flicker, because sending a question scrolls the page by script. In windows under 480 px high it scrolls away, because the ask box already takes much of the room.
- **Phone header:** the name, "New chat" and a menu button on one row, each at least 44 px tall. The links and the theme toggle are in the menu, because with all of them showing there is too little room for a name. The menu is the browser's own popover, so it needs no script, closes with Escape or a tap outside, and can use the same list of links as the wide row.
- **New chat** clears the chat at once and offers "Undo" in the status line, rather than asking first: the button is always in reach, so it will be pressed by mistake, and a confirmation would slow down everyone who meant it.

## Connect via MCP

A site that runs the MCP server can show visitors how to use it from their own AI tool ([#36](https://github.com/philhutch/OnRecord/issues/36)). `--mcp-url` turns it on. Without it, the pages don't mention MCP.

![A quiet "Connect via MCP" link under the landing page opens a dialog with the server's address and steps for each AI tool](design/connect-via-mcp/wide.png)

![The same on a phone in the dark theme, with the steps for Claude Code open](design/connect-via-mcp/phone.png)

- **Where:** a text link at the foot of the landing page, the resume and any extra page that has `{{connect}}`. Few visitors know what MCP is, so it stays out of the top bar and the starter chips. During a chat and while the paste box is open it is hidden, because there the ask box is the end of the page.
- **A dialog,** so the visitor keeps their place. It opens and closes with the browser's own button commands, so it works without JavaScript too. The script opens it in older browsers and runs the Copy buttons.
- **The address first,** because every tool needs it and many need nothing else. The steps for each tool are folded, since a visitor only wants one of them.
- **Steps or text to copy, whichever the tool's own documentation recommends.** Claude and VS Code add a server through their own screens, so they get steps. Claude Code gets a command, and Cursor (now Grok Build) a settings file entry. Claude Desktop's `claude_desktop_config.json` is left out: servers on the web are added as connectors instead.
- **The server's name** in a visitor's settings comes from the address, such as `mcp-example-com`. It is different for each site, so a recruiter can add several, and has only characters that every tool takes.
- **The address is checked at build time.** It can hold no characters that mean something in a terminal, because visitors paste it into one.

These steps were checked against each tool's documentation on 1 January 2027: [Claude](https://claude.com/docs/connectors/custom/remote-mcp), [Claude Code](https://code.claude.com/docs/en/mcp-quickstart), [VS Code](https://code.visualstudio.com/docs/agent-customization/mcp-servers) and [Cursor](https://docs.grok.com/build/agents-window/mcp.md). They change, so check them again when one stops working.

Before turning it on, make sure a visitor's tool can use the server:

- It has a public `https` address. Claude connects from Anthropic's servers, not from the visitor's computer, so an address on a private network doesn't work there. Nor does the local one in the Aspire preview: try that with Claude Code or VS Code.
- Behind a proxy, `Mcp:Proxy:TrustedProxies` is set, or all visitors share one rate limit ([hosting.md](hosting.md#behind-a-proxy)).
- The tools in the guide don't run in a web page, so they need no `Mcp:AllowedOrigins`. An MCP client that does gets `403` until its origin is listed ([hosting.md](hosting.md#cors)).

## Engine and site split

| In OnRecord (this repo) | In each person's private site repository |
| --- | --- |
| Reference chat front end ([#30](https://github.com/philhutch/OnRecord/issues/30)), job match ([#33](https://github.com/philhutch/OnRecord/issues/33)), the static build step ([#29](https://github.com/philhutch/OnRecord/issues/29)), the overview lookup ([#28](https://github.com/philhutch/OnRecord/issues/28)), small-talk replies in the knowledge format ([#27](https://github.com/philhutch/OnRecord/issues/27)), the chat API and contact message ([#17](https://github.com/philhutch/OnRecord/issues/17)). | The knowledge folder, copy (landing line, starter chips, notice wording), styling, settings (retention days, log period), and the deploy workflow that pulls a tagged OnRecord version and publishes the built output. |
