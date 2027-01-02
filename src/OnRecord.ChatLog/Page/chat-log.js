// The chat log page (docs/chat-log-page.md). It gets every chat at once from GET /api/chats and searches them here, so that
// what you search for never leaves the page. Visitors wrote this text, so it only ever goes in as text, never as HTML.
const find = (name) => document.querySelector(`[data-${name}]`);
const [side, tools, search, filters, count, note, again, list, main, when, about, turns] =
  ["side", "tools", "search", "filters", "count", "note", "again", "list", "chat", "when", "about", "turns"].map(find);

const language = document.documentElement.lang;
const format = (options) => new Intl.DateTimeFormat(language, options);
const time = format({ hour: "numeric", minute: "2-digit" });
const day = format({ month: "short", day: "numeric" });
const minute = 60_000;

let chats = [];
let retentionDays = 0;
let filter = "all";

// Elements

function element(name, { text, dataset, ...properties } = {}, ...children) {
  const made = Object.assign(document.createElement(name), properties);
  if (text !== undefined) made.textContent = text;
  Object.assign(made.dataset, dataset);
  made.append(...children);
  return made;
}

// Something a visitor wrote, or the answer to it, in whichever direction its language runs.
const said = (text) => element("p", { text, dir: "auto" });

// Words

const many = (number, one, more = one + "s") => `${number} ${number === 1 ? one : more}`;
const firstLine = (text) => text.split("\n").map((line) => line.trim()).find((line) => line) ?? "";
const title = ({ question, jobPosting }) => (jobPosting ? "Job posting: " : "") + firstLine(question);
const unanswered = (chat) => chat.turns.filter((turn) => turn.unanswered).length;

// Without accents or capitals, so that a search doesn't need them.
const plain = (text) => text.normalize("NFKD").replace(/\p{M}/gu, "").toLowerCase();

function contents({ turns }) {
  const postings = turns.filter((turn) => turn.jobPosting).length;
  const questions = turns.length - postings;
  return [postings && many(postings, "posting"), questions && many(questions, "question")].filter(Boolean).join(", ");
}

function shortDay(date) {
  const today = new Date();
  const yesterday = new Date(today);
  yesterday.setDate(today.getDate() - 1);
  return date.toDateString() === today.toDateString() ? "Today"
    : date.toDateString() === yesterday.toDateString() ? "Yesterday"
    : day.format(date);
}

const fullDay = (date, options) =>
  format({ month: "long", day: "numeric", year: date.getFullYear() === new Date().getFullYear() ? undefined : "numeric", ...options }).format(date);

function length(from, to) {
  const minutes = Math.round((to - from) / minute);
  return minutes < 1 ? ""
    : minutes < 60 ? ` in ${many(minutes, "minute")}`
    : minutes < 24 * 60 ? ` in ${many(Math.round(minutes / 60), "hour")}`
    : ` over ${many(Math.round(minutes / 60 / 24), "day")}`;
}

// The list

const shows = {
  all: () => true,
  unanswered: (chat) => unanswered(chat) > 0,
  postings: (chat) => chat.turns.some((turn) => turn.jobPosting),
};

function matches(chat) {
  const source = filter.startsWith("source:") ? filter.slice("source:".length) : null;
  return (source === null ? shows[filter](chat) : chat.source === source) && chat.searched.includes(plain(search.value.trim()));
}

function item(chat) {
  const open = unanswered(chat);
  const facts = [`${shortDay(chat.start)}, ${time.format(chat.start)}`, contents(chat), chat.source, open && `${open}\u00a0unanswered`];
  return element("li", {}, element("a", { className: "log-item", href: "#" + chat.id },
    element("span", { className: "log-first", dir: "auto", text: title(chat.turns[0]) }),
    element("span", { className: "log-small", text: facts.filter(Boolean).join(" · ") })));
}

function showList() {
  const shown = chats.filter(matches);
  list.replaceChildren(...shown.map(item));
  const kept = `in the last ${many(retentionDays, "day")}, newest first`;
  count.textContent = shown.length === chats.length ? `${many(chats.length, "chat")} ${kept}` : `${shown.length} of ${many(chats.length, "chat")} ${kept}`;
  say(shown.length === 0 ? "No chats match." : "");
  showChat();
}

function showFilters() {
  const sources = [...new Set(chats.map((chat) => chat.source).filter(Boolean))].sort();
  filters.append(...sources.map((source) =>
    element("button", { type: "button", className: "onrecord-chip", ariaPressed: "false", text: source, dataset: { filter: "source:" + source } })));
}

// A chat

function turn({ at, question, answer, draft, lookups, jobPosting, unanswered }) {
  const asked = element("div", { className: "onrecord-message", dataset: { from: "visitor" } }, said(jobPosting ? title({ question, jobPosting }) : question));
  if (jobPosting) asked.append(more("Show the posting", question));

  const facts = element("p", { className: "log-small", text: time.format(new Date(at)) });
  if (!jobPosting && lookups.length > 0) facts.append(` · Looked up: ${lookups.join(", ")}`);
  if (unanswered) facts.append(" · ", element("span", { className: "log-unanswered", text: "Unanswered" }));
  const replied = element("div", { className: "onrecord-message", dataset: { from: "answer" } }, said(answer));
  if (draft) replied.append(more("Show the answer before it was translated", draft));
  replied.append(facts);
  return [asked, replied];
}

const more = (label, text) => element("details", {}, element("summary", { text: label }), said(text));

function showChat() {
  const id = location.hash.slice(1);
  // A search or a filter that leaves out the open chat hides it here too, until the list has it again.
  const asked = chats.find((chat) => chat.id === id && matches(chat));
  document.body.dataset.view = asked ? "chat" : "list";

  // A wide window has room for a chat beside the list, so it starts with the newest one.
  const chat = asked ?? chats.find(matches);
  main.hidden = !chat;
  for (const link of list.querySelectorAll("a")) {
    link.ariaCurrent = chat && link.hash === "#" + chat.id ? "true" : null;
  }

  if (!chat || main.dataset.chat === chat.id) return;
  main.dataset.chat = chat.id;
  const ends = new Date(chat.start);
  ends.setDate(ends.getDate() + retentionDays);
  when.textContent = fullDay(chat.start, { weekday: "long", hour: "numeric", minute: "2-digit" });
  about.textContent = [
    contents(chat) + length(chat.start, new Date(chat.turns.at(-1).at)),
    chat.source && `came from ${chat.source}`,
    `kept until ${fullDay(ends)}`,
  ].filter(Boolean).join(" · ");
  turns.replaceChildren(...chat.turns.flatMap(turn));
  main.scrollTop = 0;
}

// Loading

function say(text, isError = false) {
  note.textContent = text;
  note.dataset.kind = isError ? "error" : "";
  again.hidden = !isError;
}

// The sign-in has ended. Loading the page again starts a new one, unless that was just tried and didn't help.
function signInAgain() {
  const last = Number(sessionStorage.getItem("signed-in-again"));
  if (Date.now() - last < minute) {
    say("You're signed out, and signing in again didn't help.", true);
    return;
  }

  sessionStorage.setItem("signed-in-again", Date.now());
  location.reload();
}

async function load() {
  say("Loading the chats…");
  let answer;
  try {
    const response = await fetch("/api/chats");
    if (response.status === 401 || response.status === 403) return signInAgain();
    if (!response.ok) throw new Error(`The chats came back with status ${response.status}.`);
    answer = await response.json();
  } catch (error) {
    console.error(error);
    say("The chats can't be read right now. If that lasts, the app's own log says why.", true);
    return;
  }

  sessionStorage.removeItem("signed-in-again");
  retentionDays = answer.retentionDays;
  chats = answer.chats.map((chat) => ({
    ...chat,
    start: new Date(chat.startedAt),
    searched: plain(chat.turns.flatMap((turn) => [turn.question, turn.answer, turn.draft ?? ""]).join("\n")),
  }));
  find("reader").textContent = answer.reader ? `Signed in as ${answer.reader}` : "";
  if (chats.length === 0) {
    say(`No chats yet. They show up here after a visitor asks something, and stay for ${many(retentionDays, "day")}.`);
    return;
  }

  tools.hidden = false;
  showFilters();
  showList();
}

search.addEventListener("input", showList);
again.addEventListener("click", load);
filters.addEventListener("click", (event) => {
  const chosen = event.target.closest("[data-filter]");
  if (!chosen) return;
  filter = chosen.dataset.filter;
  for (const chip of filters.querySelectorAll("[data-filter]")) chip.ariaPressed = String(chip === chosen);
  showList();
});

// Opening a chat changes the address, so the browser's Back button returns to the list. Where only one of the two fits,
// the focus and the scroll position move along.
addEventListener("hashchange", () => {
  const before = main.dataset.chat;
  showChat();
  if (!side.checkVisibility()) {
    scrollTo(0, 0);
    when.focus({ preventScroll: true });
  } else if (!main.checkVisibility()) {
    list.querySelector(`[href="#${CSS.escape(before ?? "")}"]`)?.focus();
  }
});

load();
