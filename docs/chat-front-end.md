# Reference chat front end

The landing page and chat that the static build step (`OnRecord.SiteBuilder`, [static-site.md](static-site.md)) writes as `index.html` and `assets/chat.js`. It is plain HTML, CSS and JavaScript with no third-party scripts, trackers or fonts, and it calls the chat API's `POST /chat` and `POST /match`. Design and reasons: [web-front-end.md](web-front-end.md) for the chat, [job-match.md](job-match.md) for a pasted job posting. Tracking issue: [#30](https://github.com/philhutch/OnRecord/issues/30).

## Try it with the example person

**With Aspire (one step):** run `OnRecord.AppHost` (F5 in Visual Studio, or `dotnet run --project src/OnRecord.AppHost`) and open **Site preview** in the dashboard. The `site-preview` resource (`OnRecord.SitePreview`, dev only) builds the site from the same `knowledge-path` at startup with the chat pointed at `chat-api`, and `chat-api` allows the preview's origin. Restart `site-preview` from the dashboard to pick up edits to the knowledge folder. The preview starts without waiting for `chat-api`, so the overview card and resume page work while the dashboard is still asking for the model settings.

`OnRecord.SitePreview` also runs on its own (`dotnet run --project src/OnRecord.SitePreview`, on http://localhost:5090 with the chat at http://localhost:5081). Without Aspire, start the chat API with `Chat__AllowedOrigins__0=http://localhost:5090` so it accepts the preview's calls. Settings: `Knowledge:Path`, `Site:ApiBase`, `Site:ChatDays`, `Site:LogDays`, `Site:MaxQuestionLength`, `Site:MaxPostingLength`, `Site:RelatedWork` (`true` or `false`), `Site:McpUrl` and `Site:Templates` (a templates folder). It is never deployed: real sites publish the build output to a static host.

**Without Aspire:**

```
dotnet run --project src/OnRecord.SiteBuilder -- --knowledge examples/jordan-sample --out site --api-base http://localhost:5081
```

Then serve the `site` folder with any static file server (for example `python3 -m http.server 8080 --directory site`) and start the chat API (set up as in the README) with that page's origin allowed, for example `Chat__AllowedOrigins__0=http://localhost:8080`.

The overview chip, the resume page, "New chat" and the theme toggle work without the API. Small talk ("hi") is answered without calling the model, and so is a job posting, unless [related work](job-match.md#related-work) is on. [`examples/postings/`](../examples/postings/README.md) has some to paste.

## What a visitor sees

- **Landing:** name, one line (headline, location, availability), the ask box, four starter chips and the notice.
- **Top bar:** the same on every page: the name, Chat, Resume, the profile links from `profile.yaml`, Contact (a `mailto:` link until the contact form, [#17](https://github.com/philhutch/OnRecord/issues/17)), "New chat" once a chat has started, and the theme toggle. The current page is underlined. It stays in view while the page scrolls, except in windows under 480 px high, such as a phone on its side. Under 860 px wide the links and the theme toggle are in a menu, which works without JavaScript. In browsers without the popover API the links wrap onto their own row instead.
- **Overview chip:** shows the overview card that is already in the page, built from the knowledge folder, with the other starter chips under it. No chat call, so it is instant, free and doesn't count against the rate limit.
- **Job-posting chip:** a paste box takes the ask box's place, with its own notice. "Back to chat" returns to the same spot, and what is in either box stays there. While a posting is in the paste box, "Back to your posting" is under the ask box, because an ordinary answer has no other button that leads there. Under a wide window's introduction it scrolls into view; on phones it replaces the introduction, so "Match posting" stays in reach.
- **A posting pasted into the ask box:** the ask box would cut it at its limit without a word, so a paste that it has no room for goes to the paste box instead, whole, with a line that says why. What is in the ask box already counts too, and stays there. The same goes for text that is dropped, or comes from a phone keyboard's own clipboard. A few words (one line of at most 200 characters) are no posting. They stay out, and a line says that the question is too long. Typing at the limit just stops, with the counter in view.
- **Two postings:** when the paste box has a posting already, a new one that is pasted into the ask box takes its place, and "Swap them" in the status line brings the other one back. That one isn't lost when the line goes: it is offered again each time the box opens, and goes back in the box once that is empty.
- **Over the paste box's limit:** nothing is cut. The counter says by how much, and "Match posting" waits.
- **What is on record for a posting:** the visitor's message is the posting's first line, shortened to about 80 characters, with the whole text folded under it. The answer has the posting's requirement lines in up to four groups, required ones before nice-to-have ones, with the words that matched marked. When a skill matched by another name than its own (an alias), its own name appears under the line as "{words}: {skill}". Under a line are up to three projects, more when it takes more to show every skill, and "3 more" opens the rest in place. A project that shows only some of the line's skills names them. When the API has [related work](job-match.md#related-work) turned on, the work that AI picked for the line comes next, labelled "Related, picked by AI" or "Closest on record, picked by AI": the skills, the projects or the employer, and one sentence from the record. Lines where only AI found something have a group of their own. The introduction says whether AI looked at the lines, and a line that it didn't get to says so. "Ask about this" sends that one line to the chat as a question. When AI picked something, the question names it. Like every chip, the button leaves what is typed in the ask box alone. Lines over 300 characters don't have it. The lines that were skipped can be opened at the end, above chips for the project that comes up most, contact and another posting. [job-match.md](job-match.md#what-the-visitor-sees) has the reasons.
- **Thread:** visitor bubbles right, answers left with their tap-to-ask suggestions. A `SmallTalk` answer gets the starter chips under it. Answers show a small, safe set of Markdown: `#` to `######` headings (as `h3`, or `h4` from `###` down, marked `data-answer-heading`), `- ` and `1. ` lists (marked `data-answer-list`), `**bold**`, `*italic*`, `` `code` ``, `[text](https://...)` links, and web and email addresses as links. The answer prompt asks for a list when an answer has three or more separate points, each starting with a short bold label, so a visitor can skim the labels; shorter answers stay plain sentences. Links only go to `http`, `https` or `mailto` addresses, anything else (such as a table) shows as written, and answers are never read as HTML. "Copy chat" copies answers without the Markdown marks.
- **Asking:** the question shows at once and scrolls to the top of the window, under the top bar, with a waiting message under it where the answer will appear. When a long question would leave no room for that above the ask box, the waiting message is scrolled into view instead. The answer takes that place, and the page doesn't scroll when it arrives, so a visitor who is reading elsewhere isn't pulled back. The overview card and the result for a posting are shown the same way. On touch screens the on-screen keyboard closes, or stays closed after a chip is tapped.
- **Waiting:** three pulsing dots and "Checking [name]'s record…" in the thread, hidden from screen readers. They get the same words from the status line (`role="status"`), which is visually hidden meanwhile and set once per question, so the wait is announced once, even when the human check runs in between. The answer is announced once, from a visually hidden line the script adds (`data-announcer`, `aria-live="polite"`), and the status line is cleared. The thread itself is not a live region: the script sets `aria-live="off"` on it, because some screen readers (Narrator among them) read an earlier message again when a `role="log"` thread grows. Picking the overview chip announces the card the same way. Of a posting's result, only the heading and the introduction are announced, because hearing every line can take minutes. The send button is disabled meanwhile, so a question can't be sent twice, and the chips are dimmed.
- **Motion:** new messages fade in, scrolling is smooth, the ask box glides to its new place when a chat starts or is cleared, and buttons answer a press. It never delays sending a question or showing an answer. Visitors whose device asks for reduced motion get none, and a restored chat appears at once.
- **Moving between pages:** following a link between the chat, the resume page and any extra page fades the old page out while the new one fades in and rises a little, in both directions. The top bar holds still. It is one CSS rule (`@view-transition`), so links stay ordinary links; browsers that don't support it, and visitors who ask for reduced motion, get a plain page change.
- **Errors:** for 400, 429, 503 or no connection, the question or posting is taken back out of the thread and put back in its box, and the status line says what happened and that the overview and resume still work. When the visitor has put something else in the box meanwhile, that stays, because they may still be typing. "Swap them" then puts in what was sent. A posting in which no requirement was found goes back too, with the API's advice.
- **Saved chat:** the messages and conversation id stay in the browser (`localStorage`) for the set number of days after the last answer, then are dropped. With 0 days they are kept in `sessionStorage`, until the tab closes. "New chat" (in the top bar) and "Copy chat" (under the ask box) appear once a chat has started. "New chat" also drops an answer still on its way. The status line then offers "Undo" until it has something newer to say, such as that the next question is on its way, or the page is left. Undo brings back the turns that were complete, with the date they were saved, so it doesn't extend how long the chat is kept. A question or posting that was still waiting goes back in its box. "Copy chat" copies what the visitor sees: parts of the overview card that a site hides with CSS (`display: none`), such as availability, are left out. A result is copied in its groups, with "Matched: C# and .NET." in the place of the marks, and with the labels on what AI picked. Of the posting itself only the first line is copied, because the visitor has the rest.
- **Light and dark:** follows the device until the visitor uses the toggle; the choice is saved and applied before the page paints (the script is loaded in `<head>` without `defer` for this). Toggling back to the device's own theme forgets the choice, and other open tabs follow.
- **Contrast themes and text direction:** under Windows contrast themes (`forced-colors`), the filled buttons (send, overview and "Match posting"), the pressed theme toggle (its moon is also filled, and in the menu it has a check mark) and the visitor's bubbles keep a visible border, and the words that matched are underlined. Spacing and separators use logical properties, so a page with `dir="rtl"` mirrors correctly. When `POST /chat` returns a `language` different from the page's own `lang`, the script sets `lang` (and `dir="rtl"` for right-to-left languages) on the rendered answer blocks and translated suggestion chips, and preserves it across reloads.
- **Connect via MCP:** on a site that gives its MCP server's address, a link at the foot of the landing page and the resume opens a guide to connecting an AI tool ([web-front-end.md](web-front-end.md#connect-via-mcp)). It is hidden during a chat and while the paste box is open.
- **Without JavaScript:** the overview card is shown as the page, with the header links. Search engines see the same.

## Settings

Set when building, so the page needs no separate config file:

| Option | Default | What it does |
| --- | --- | --- |
| `--api-base <url>` | (same site) | Where the chat API is, such as `https://api.example.com`. Empty means `/chat` on the same site. Must be an `http(s)` address or a path starting with `/`, with no query. |
| `--chat-days <days>` | 7 | Days the chat stays in the visitor's browser. 0 keeps it until the tab closes. |
| `--log-days <days>` | 90 | For the notice: match the API's `Chat:Log:RetentionDays`. |
| `--max-question-length <n>` | 1000 | Match the API's `Chat:MaxQuestionLength`. A counter appears near the limit. |
| `--max-posting-length <n>` | 8000 | Match the API's `Chat:Match:MaxPostingLength`. The paste box always shows a counter. |
| `--related-work` | off | Add it when the API's `Chat:Match:RelatedWork:Enabled` is on. The notice under the paste box then says that an AI looks for related work. The result needs no setting: it follows what the API sends. |
| `--mcp-url <url>` | (none) | The public address of your MCP server, such as `https://mcp.example.com/mcp`. Adds the "Connect via MCP" guide to the pages. |

## Hosting the pages and the API on different origins

When the pages are on one host (a static site host) and the API on another (`api.example.com`), the browser checks CORS:

- List the pages' origin in the API's `Chat:AllowedOrigins`, such as `https://example.com`. The API allows `GET` and `POST` with the `Content-Type` and `X-OnRecord-Session` headers, which is all the page sends.
- The page sends no cookies or credentials (`credentials: "omit"`), so no credentialed CORS is needed.
- A header added by a `beforeSend` hook (below) must also be allowed by the API.
- A Content Security Policy for the pages needs `connect-src` to include the API's origin. The pages have no inline scripts or styles, so `script-src 'self'` and `style-src 'self'` work. The human check solves its puzzle in a worker started from a `blob:` address; allow it with `worker-src blob:`, or leave it out and the puzzle is solved on the page instead (a little less smooth while typing, same result).

## Link source tag

When the page address has a `from` tag, such as `/ask?from=newsletter`, `chat.js` reads it once when the page loads and sends it as `source` with the first question or posting of each chat (not with later ones). It sends only a value shaped like a tag, 1 to 24 letters, digits or hyphens, folded to lower case. No other part of the address goes to the chat API: its calls to `/chat`, `/match`, `/chat/challenge` and `/chat/session` are sent with no `Referer` header. (The request for the page itself goes to the static host with the whole address, as any link does.) The API keeps the tag only when the owner lists it in `Chat:SourceTags` ([hosting.md](hosting.md#where-chats-come-from-link-source-tags)). A `beforeSend` hook sees it as `request.body.source` and may change or delete it.

## Human check

When the API's human check is on (`Chat:HumanCheck`, see the API's [hosting guide](hosting.md#human-check)), `chat.js` handles it with nothing to set up:

1. When the visitor first focuses the ask box or the paste box, it fetches a puzzle from `GET /chat/challenge` and solves it in the background. If that answers 404 (the check is off), it stops asking for the rest of the tab. A question sent while that puzzle is still being solved waits for it, rather than going without a token and being turned away.
2. It swaps the solution for a session token at `POST /chat/session` and keeps the token in `sessionStorage` (this tab only, no cookie), under a key that names the API, so two chats on one site that use different APIs don't mix their tokens. It stops using a token a minute before it expires (a quarter of its life for tokens shorter than four minutes), so a token doesn't run out on the way.
3. Every question and posting carries the token in the `X-OnRecord-Session` header. If the API answers 401 (the token expired, or the check was turned on later), the script solves a new puzzle and sends the question once more.

If the puzzle can't be solved (the browser's hashing fails, or it takes more than 30 seconds), the question goes back in the box with a message, as with any other failure; the page never waits for ever. The puzzle is ALTCHA-compatible proof of work: find `n` where SHA-256(`salt` + `n`) in hex equals `challenge`. A browser solves the default size in well under a second; a script has to do the same for every session it wants. Nothing is loaded from another company. The page needs a secure context (https, or `localhost` while developing) for the browser's hashing.

## Make it your own

Behaviour, markup and look are separate (see "Behaviour separate from look" in [web-front-end.md](web-front-end.md)).

- **Copy** (starter chips, placeholder, notices, the paste box, the wording of a result) lives in `index.html`. Export the defaults with `--export-templates <folder>`, edit them, and build with `--templates <folder>`. The placeholders are listed in [static-site.md](static-site.md), and the ones in a result [below](#the-wording-of-a-result).
- **Look** lives in `onrecord.css`: override the custom properties at the top, or replace the file. Answer headings also read `--onrecord-answer-heading-size` and `--onrecord-answer-subheading-size`, code reads `--onrecord-mono`, and source links read `--onrecord-source-size`, when a site sets them. `--onrecord-motion-time` (220ms) sets the speed of all motion, and `0s` switches it off. If your ask box area is much taller or shorter than the default, set `--onrecord-answer-space`, the room kept under the latest question (window height minus the question and the ask box area). `--onrecord-bar-height` (57px) sets the height of the top bar, which new questions and links into the resume are kept clear of; a site with its own bar that stays in view sets `scroll-padding-top` on `html` to that bar's height. Hide sources with `[data-sources] { display: none; }`, or turn them off in the API with `Chat:MaxSources` set to 0.
- **Layout:** rearrange the markup freely; the script finds elements only by these `data-` attributes.

| Attribute | On | What the script does with it |
| --- | --- | --- |
| `data-chat` | The chat's outer element | Reads `data-api-base`, `data-resume-url` (default `resume/`), `data-chat-days` and `data-name`. Sets `data-state` to `landing` or `thread`, `data-busy` while waiting, and `data-job` while the paste box is open. |
| `data-thread` | The message list | Adds messages. Each has `data-message`, `data-from` (`visitor` or `answer`) and, on answers, `data-outcome` (`Answered`, `SmallTalk`, `Overview` or `Matched`). Hidden until the first message. The script sets `aria-live="off"` on it, so it is never a live region (see Waiting). |
| `data-pending` | Added by the script to the thread | The waiting message, until the answer or an error replaces it. |
| `data-new`, `data-latest` | Set by the script in the thread | `data-new`: added during this visit, not restored, so the stylesheet animates it. `data-latest`: the newest reply, which the stylesheet keeps room for. |
| `data-announcer` | Added by the script after the thread, in the same container | A visually hidden `aria-live="polite"` line that screen readers hear each answer, or the overview card, from. Emptied when a new question starts and by New chat. |
| `data-sources` | Added by the script under an answer | The resume sections behind the answer, as links to `data-resume-url` + `#anchor`. Each link has `data-source` (`project` or `role`). Left out when the answer has none. |
| `data-composer` | The ask box area | Shown when the script runs (hidden without JavaScript). |
| `data-ask-form`, `data-question`, `data-send` | The form, text area and send button | Enter sends and Shift+Enter adds a line, on keyboards; the text area's `maxlength` is the limit. |
| `data-counter` | A text element | Shows "n of max characters" near the limit. |
| `data-status` | A `role="status"` element | Waiting text, errors, "Chat copied." and "Chat cleared." with an "Undo" button the script adds (`data-undo`), or a "Swap them" button (`data-swap`); `data-kind` is `waiting` (visually hidden, because the thread shows the wait) or `error`. |
| `data-starters` | The starter chip list | Hidden once a chat starts; copied under the overview card and small-talk replies. |
| `data-ask` | A button | Sends its value, or its text when the value is empty. |
| `data-action="overview"` | A button | Shows the overview card in the chat. |
| `data-action="job-match"` | A button | Opens the paste box. |
| `data-action="chat"` | A button | Closes it again. |
| `data-related-work` | The chat's outer element, and parts of the ask box area | On the outer element, `on` or `off` from the build. Of the parts that have it too, only the ones with the same value stay. |
| `data-draft` | A button with `data-action="job-match"`, under the ask box | Shown while there is a posting in the paste box that isn't sent yet. |
| `data-when` | Parts of the ask box area | `job` is shown while the paste box is open, `chat` the rest of the time. |
| `data-job-form`, `data-posting`, `data-match-posting` | The paste box: its form, text area and send button | `data-max-length` on the text area is the limit. Don't add a `maxlength`: browsers cut a longer paste without saying so. |
| `data-posting-counter` | A text element | Shows "n of max characters", and has `data-over` when the text is over the limit. |
| `data-template` | Three `template` elements | What a posting and its result look like in the chat: see [the wording of a result](#the-wording-of-a-result). |
| `data-static-overview` | Wraps the overview card | The card (`data-overview`) is copied from here. CSS hides it when the script runs (`:root[data-onrecord-js]`). |
| `data-new-chat`, `data-copy-chat` | Buttons | Clear the saved chat; copy the chat as text. Shown once a chat has started. |
| `data-theme-toggle` | A button | Switches light and dark, with `aria-pressed`. Works on the resume page too. The default bar has two, one of them in the menu. |
| `data-connect-open` | The "Connect via MCP" button in `connect.html` | The browser opens the dialog that `commandfor` names. The script does it in browsers that don't know `commandfor` yet. |
| `data-copy` | A block with text to copy, in `connect.html` | Its `data-copy-button` copies the text of its `data-copy-text`, and its `data-copy-status` says how that went. The button stays hidden where the browser can't copy. |
| `data-site-menu` | The links' `popover` element in `header.html` | Closed by the script after a link in it is followed, or when its button (`popovertarget`) is no longer shown. |

The script never sets styles, apart from one animation: the ask box gliding between its two places (`element.animate()`), which a stylesheet can't express. It sets `hidden`, `disabled`, `aria-pressed`, `aria-live` on the thread and the `data-` attributes above, and on `<html>` it sets `data-onrecord-js` and `data-theme`.

### The wording of a result

A pasted posting and its result have more words than any other answer, so all of them are in `index.html`, in three `<template>` elements inside the chat. The script copies a template, fills in the words that are in single braces, and leaves out the parts that don't apply. The build fills in `{{name}}` and the other placeholders first. What goes in is always text, never HTML, whatever the posting holds.

| `data-template` | What it is | Words the script fills in |
| --- | --- | --- |
| `posting` | The visitor's message. Its first paragraph is also what "Copy chat" copies. | `{title}`, the posting's first line, and `{posting}`, all of it |
| `match` | The result, without its lines | `{project}`, the project that is in view beside the most lines, and `{count}`, how many lines were skipped. `{line}` in `data-match-skipped-line` |
| `match-row` | One line of the posting | `{line}`, `{words}`, the ones that matched, and `{work}`, what AI picked for it. `{words}` and `{skill}` in `data-match-as`. `{title}` and `{skills}` in `data-match-project`. `{count}` and `{line}` in `data-match-more`. `{skill}` and `{note}` in `data-match-note`. `{skills}` and `{quote}` in `data-match-related` |

A word in braces also works in `data-ask`, `data-ask-related`, `data-ask-closest` and `aria-label`. Any other word in single braces stays as it is.

These attributes tell the script what each part is for. The ones marked * are needed, for the groups `found`, `listed` and `open`. Leave out any of the others to do without that part.

| Attribute | On |
| --- | --- |
| `data-posting-text` | The folded text of the posting. Left out when the first line is all there is. |
| `data-match-intro` | The heading and introduction, which screen readers hear when the result arrives. |
| `data-match-with-ai`, `data-match-without-ai` | Two versions of the introduction: the first when AI looked at any line, the second when it didn't. |
| `data-match-group` * | A group: `found` for lines with a skill that a project shows, `listed` for lines with only skills that no project shows, `related` for lines where only AI found something, and `open` for the rest. Left out when it has no lines. |
| `data-match-rows` * | Where a group's lines go. |
| `data-match-skipped`, `data-one`, `data-many`, `data-match-skipped-line` | The skipped lines: the block, the words for one line and for several, and each line. |
| `data-match-top` | The chip that asks about `{project}`. Left out when no project is beside any line. |
| `data-match-line` *, `data-match-text` * | The posting's line with anything that belongs to it, and the place for its text. The matching words in it are `mark` elements. |
| `data-match-optional` | Shown for a nice-to-have. |
| `data-match-words` | The matching words as text, for screen readers and "Copy chat". |
| `data-match-as` | Shown once per skill that matched only by another name than its own (such as an alias), to show the skill's own name even without a `note`. |
| `data-match-shown`, `data-match-project`, `data-match-some`, `data-match-more` | The projects: the block, each project with its link, the skills it shows when those aren't all of them, and the button that opens the rest. Without that button, every project shows. |
| `data-match-note`, `data-match-unshown` | A skill's own note, and the words for a skill without a project beside one that has some. |
| `data-match-related` | Work that AI picked for the line, once for each: up to one that is related and one that is close, and a row of its own for the jobs behind a line about years, or for a sentence about other work. The script adds `data-link`, `related` or `closest`, for the styles. The projects and notes in it use the attributes above. |
| `data-match-is-related`, `data-match-is-closest` | In it, the two labels. Keep both, and keep them saying that AI picked the work and which of it is only close. |
| `data-match-skills`, `data-match-quote`, `data-match-first` | In it, the names of the skills, the sentence from the record, and the words for a sentence that is from the first of several projects. |
| `data-match-unread` | Shown for a line that AI didn't get to, when it looked at others. |
| `data-ask-related`, `data-ask-closest` | On the button with `data-ask`: what to ask instead when AI picked something related, or only something close. Keep "close" for the second one. Asked for close work about a line that the record does show, the chat answers that it is something else. |

A site that keeps its own `index.html` from before there was a paste box needs no change. The job-posting chip then focuses the ask box, with the placeholder from its `data-placeholder`, until the site adds the paste box and these templates. When the paste box is there and a template lacks something it needs, the chip does the same, and the browser's console says what is missing.

A site with templates from before the related work needs no change either. Without the group `related`, or without `data-match-related` in `match-row`, the result shows the matching words only, whatever the API sends.

## Hooks for a site's own script

A site can add its own script after `chat.js` (a `defer` script runs in time: a question asked before it has loaded shows at once, but is sent only after) and register hooks:

```js
// Runs before each question is sent; may be async. Change the request in place, or throw to cancel the send
// (the question goes back in the box and the error's message is shown). The built-in human check has already added
// its X-OnRecord-Session header by then.
OnRecordChat.on("beforeSend", async (request) => {
  // request = { url, headers, body: { message, conversationId, source? } }
  // A pasted job posting goes to another url, with posting in the place of message.
  request.headers["X-Example-Token"] = await getToken();
});

// Runs after each answer is shown, with the answer's element and the parsed POST /chat response (which includes
// its sources), for example to track which answers visitors get. For a job posting it is the POST /match response.
OnRecordChat.on("afterAnswer", (element, response) => { /* ... */ });
```
