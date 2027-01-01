# Design and style guide

What an OnRecord site should look and feel like, and why. Read it before adding a page, changing a template or touching `onrecord.css`, so that new work looks like it belongs.

This page holds the rules and reasons. The rest lives elsewhere:

- **Exact values:** the custom properties at the top of [`onrecord.css`](../src/OnRecord.Infrastructure/Site/Templates/onrecord.css). If this page and the stylesheet disagree, the stylesheet is right and this page needs fixing.
- **The visitor's journey, mockups and choices:** [web-front-end.md](web-front-end.md).
- **How the chat behaves, and its `data-` hooks:** [chat-front-end.md](chat-front-end.md).
- **How a site changes the look:** [static-site.md](static-site.md#make-it-your-own).

- **Every piece on one page:** [`design/style/style-sheet.html`](design/style/style-sheet.html). Open it from a clone. It uses the real stylesheet, so it always shows the current style.

![The landing page, a chat and the resume of the made-up example person, in the light and dark themes](design/style/pages.png)

## Principles

1. **Chat first.** The ask box is the main thing on the landing page. Anything added there has to earn its place beside it.
2. **Calm and simple.** System fonts, one accent colour, thin borders and plenty of space. The person's work should stand out, not the page.
3. **Quick to read.** Visitors give the page seconds, often on a phone. Lead with the answer and keep labels to a word or two.
4. **The same everywhere.** The chat, the resume and any extra page share one bar, one column width and one set of colours.
5. **Honest.** The page says it is an AI assistant that can be wrong. Errors say what happened and what still works.
6. **Nothing from other companies.** No third-party scripts, trackers or fonts.

## Colours

Always use a custom property, never a colour code in a rule. That is what makes the dark theme work and lets a site restyle everything in one place.

| Property | Use it for | Not for |
| --- | --- | --- |
| `--onrecord-text` | Main text | |
| `--onrecord-muted` | Supporting text: dates, places, notes, links to other pages in the bar | Answers or errors |
| `--onrecord-background` | The page, the bar, the ask box | |
| `--onrecord-surface` | A quiet block on the page, such as a project | Large areas of the page |
| `--onrecord-border` | Dividers and card edges | The only edge of a control: it is too faint |
| `--onrecord-input-border` | The edge of the ask box, chips and source links | |
| `--onrecord-accent` | Links, focus rings, the current page and the one main action | Decoration, or several filled buttons side by side |
| `--onrecord-on-accent` | Text and icons on an accent fill | |
| `--onrecord-visitor` | The visitor's own messages, and the words in them that are on record | |
| `--onrecord-error` | Error text, always with words that explain it | |

![Each colour with its use, then the text sizes and corners, in both themes](design/style/colours-and-type.png)

The buttons in the bar are the exception on edges: they use the faint one, because their label or icon is enough to recognise them.

Colour never carries meaning alone. The current page has a line as well as a colour, and the pressed theme toggle has a filled moon.

A new colour needs a light value and a dark one. Dark values are written twice in the stylesheet, once for the device setting and once for the visitor's own choice, so change both.

## Type, space and corners

- **Font:** `--onrecord-font`, the device's own. It loads instantly and feels native.
- **Sizes:** use `rem`, so text follows the visitor's browser setting. Keep typing areas at 16 px or more, because iPhones zoom the page in on smaller ones.
- **Weight and size make the hierarchy.** Section headings are bold and only a little larger than the text. The landing page's name is the one large piece of type.
- **Width:** content stays within `--onrecord-width` so lines are comfortable to read. The bar spans the window.
- **Space:** `--onrecord-space` is the standard gap. Smaller gaps are mostly in steps of 4 px. Use space before adding a line or a box. In a chat answer, paragraphs are 8 px apart, and so are a paragraph and the list after it, so the opening sentence reads apart from the points.
- **Corners:** buttons 8 px, blocks and menus `--onrecord-radius`, the overview card and message bubbles 16 px, chips and source links fully round, code and marked words inside a line 4 px. Reuse one of these rather than adding another.
- **Shadows:** only on something that floats over the page, such as the phone menu or a dialog.

## Shared pieces

Use these before making something new.

![The top bar, ask box, chips, messages, source link, buttons, quiet block, a line of a job posting with its matching words marked, two with work that AI picked, and status text, in both themes](design/style/shared-pieces.png)

| Piece | Class or file | When |
| --- | --- | --- |
| Top bar | `header.html`, through `{{header}}` | Every page uses the same bar. It stays in view except in windows shorter than 480 px. |
| Header button | `.onrecord-header-button` | A small action in the bar. Outlined, so it stays quieter than the page. |
| Chip | `.onrecord-chip` | A question or action the visitor can tap instead of typing. Written the way a visitor would say it: "What has Jordan built on Azure?" |
| Filled chip | `.onrecord-chip[data-action="overview"]` | The one suggested first step. Never two in a row. |
| Filled button | `.onrecord-job-submit` | The one main action of a form that is more than a question, such as "Match posting". It says what it does, because an arrow alone wouldn't. |
| Text button | `.onrecord-text-button` | A minor action beside the main one, such as "Copy chat", or one that every line of a list has, such as "Ask about this". |
| Print button | `.resume-print` | The main action of a reading page. |
| Quiet block | `.resume-project`, `.onrecord-highlights li` | One item in a list of work. |
| Source link | `.onrecord-source` | Where an answer came from. Small and muted, because it supports the answer. |
| Dialog | `.onrecord-dialog` | Something a few visitors want, without leaving the page, such as "Connect via MCP". A `<dialog>` with its title and Close in view while the rest scrolls. |
| Text to copy | `.onrecord-copy` | An address, a command or settings, with a text button under it that names what it copies. It wraps rather than scrolls, so all of it can be read on a phone. |
| Result rows | `.onrecord-match-rows` | A list to scan line by line, such as the requirements of a job posting. Thin dividers instead of a box around each line, its action at the end, and what supports it underneath, small and muted. |
| Marked words | `mark` in `.onrecord-match` | The words of a line that are on record. Tinted and bold, so they don't depend on colour, with hidden text that names them for screen readers. A mark says that a word was found, so use it for nothing else. |
| Work that AI picked | `.onrecord-related` | Under a line of a result: what AI picked from the record for it. A label in words comes first, always, because AI can be wrong. Work that is only close also has a dashed edge on its links. The sentence is the record's own, in quotation marks and in the text colour, because it is the evidence. |

- A button does something on the page (`<button type="button">`). A link goes somewhere (`<a>`).
- Icons are simple line drawings, 20 px, inline SVG in `currentColor`. An icon with no visible label has a hidden one.
- Prefer "Undo" to "Are you sure?" when an action can be taken back.

Four mistakes to avoid:

![Do and don't: one filled button, edges with enough contrast, more than colour for the current page, and short labels](design/style/do-and-dont.png)

## Motion

Motion shows what changed, and never makes anyone wait.

- New things fade in and rise a little. Old things fade out. Nothing slides far, bounces or types itself out.
- Time it from `--onrecord-motion-time`, so one setting controls the speed.
- Put every animation inside `@media (prefers-reduced-motion: no-preference)`.
- What stays the same stays still: the bar doesn't move while the page under it changes.
- Use CSS or the browser's own `element.animate()`, not an animation library.

## Phones

- Everything works at 390 px wide, with nothing cut off and no sideways scrolling of the page. A wide diagram can scroll inside its own box.
- Main controls are at least 44 px tall. Small ones, such as source links, grow to 44 px on touch screens.
- The ask box stays in view. A form that is taller than a small window, such as the paste box for a job posting, scrolls with the page and takes the place of the introduction, so its button stays in reach.
- The bar keeps the name, "New chat" and a menu button on one row. The links and theme toggle move into the menu.
- In short windows, such as a phone on its side, the bar scrolls away so the ask box has room.

![On a phone: the landing page, a chat, the open menu, and the resume in the dark theme](design/style/phone.png)

## Light and dark

- The page follows the device until the visitor uses the toggle, then remembers the choice.
- Both themes are equal: check every change in each. The dark theme is a soft near-black with a lighter accent, not the light theme inverted.
- Colour inline SVG from the custom properties, so it follows the theme.
- Print is always black on white, without the bar or buttons.

## Accessibility

- **Contrast:** at least 4.5:1 for text and 3:1 for the edge of a control that needs one, in both themes. Check a new colour on the background, the surface and the visitor's bubble if it can appear there.
- **Keyboard:** everything works without a mouse, with a visible focus ring. Don't remove the ring unless the element around it shows one instead, as the ask box does.
- **Screen readers:** real headings, lists and labels. New answers are announced once.
- **Contrast themes:** anything shown only by a fill or background needs a border under `forced-colors`, or an underline when it is a word in a line.
- **Right to left:** use logical properties (`margin-inline-start`, not `margin-left`).
- **No JavaScript:** the overview, the resume and the links still work.

## Words on the page

- Plain, short and in sentence case: "New chat", not "Start A New Conversation".
- Link and button labels say what happens or where they go.
- Status messages are a short sentence: "Chat cleared."
- Use the same name for the same thing everywhere.

A site writes its own copy in its templates. Its chat tone comes from the engine's answer prompt and the site's knowledge folder.

## Adding a page

1. Add it as an extra page in the templates folder ([static-site.md](static-site.md#make-it-your-own)), with `{{header}}` and `{{siteStylesheet}}`.
2. Use the existing classes and custom properties. Add a rule only when nothing fits.
3. Keep looks in CSS: no inline styles, and no styling from scripts. Scripts find elements by `data-` attributes, never by class.
4. Check it at 390 px and on a wide window, in light and dark, by keyboard, with reduced motion, and printed if people will print it.

## Changing the style

Change the stylesheet and this page in the same pull request, and say why. Update the pictures in [`design/style/`](design/style/) that no longer match. Put screenshots of both themes, wide and phone, in the pull request. For a bigger change, make a mockup first with the made-up example, in [`design/`](design/).

A site that only wants its own look doesn't change anything here: it overrides the custom properties in its own `site.css`, and keeps its style notes in its own repository.
