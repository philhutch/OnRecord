// What the tests of the job match share: made-up postings and results in the shape of POST /match, and a page with a fake API that gives them.
import { json, launch, open } from "./harness.mjs";

let browser;
export async function openBrowser() { browser = await launch(); }
export async function closeBrowser() { await browser?.close(); }
export const openPage = (api, options) => open(browser, api, options);

export const SHORT = "Senior Backend Developer\n\nWhat you'll bring\n- C# and .NET\n- Kafka\n\nWhat we offer\n- Four weeks of vacation";
export const LONG = SHORT + "\n\nAbout Northwind\n" + "Northwind helps food importers run their orders. ".repeat(25).trim();

export const projects = {
  migration: { kind: "project", title: "Order platform migration", anchor: "project-order-platform-migration" },
  signIn: { kind: "project", title: "Multi-tenant sign-in", anchor: "project-tenant-authorization" },
  reporting: { kind: "project", title: "Reporting API", anchor: "project-reporting-api" },
  billing: { kind: "project", title: "Billing service", anchor: "project-billing" },
  search: { kind: "project", title: "Product search", anchor: "project-search" },
};
export const by = (project, ...skills) => ({ ...projects[project], skills });

// A requirement as the API returns it. words maps the words in the line to [skill, note?, status?].
export function line(text, words = {}, sources = [], niceToHave = false) {
  const matches = Object.entries(words).map(([word, [skill, note = null, status = "Evidenced"]]) =>
    ({ start: text.indexOf(word), length: word.length, skill, status, note }));
  return { text, niceToHave, matches, sources };
}
export const LISTED = "ListedWithoutEvidence";
export const matched = (requirements, skipped = []) => ({ conversationId: "c1", outcome: "Matched", answer: null, requirements, skipped });
export const without = (outcome, answer) => ({ conversationId: "c1", outcome, answer, requirements: [], skipped: [] });
export const simple = matched([line("C# and .NET", { "C#": ["C#"], ".NET": [".NET"] }, [by("migration", "C#", ".NET")]), line("Kafka")], ["Four weeks of vacation"]);

// Opens the page with an API that gives replies in turn (the last one again and again), and keeps the requests it gets. A reply is a
// body for a 200, a [status, body], or a function of the route. Motion is off unless a test asks for it, because clicks wait for it.
export async function start(replies, options) {
  const sent = [];
  const opened = await openPage((route, request) => {
    const path = new URL(request.url()).pathname;
    if (path !== "/match" && path !== "/chat") {
      return undefined;
    }
    sent.push({ path, ...request.postDataJSON() });
    const reply = replies[Math.min(sent.length, replies.length) - 1];
    return typeof reply === "function" ? reply(route) : Array.isArray(reply) ? json(route, ...reply) : json(route, 200, reply);
  }, { reducedMotion: "reduce", ...options });
  return { ...opened, sent };
}

export async function match(page, posting = SHORT) {
  await page.locator("[data-action=job-match]:visible").last().click();
  await page.fill("[data-posting]", posting);
  await page.click("[data-match-posting]");
}

export const result = (page) => page.locator("[data-outcome=Matched]");
export const words = (locator) => locator.evaluateAll((all) => all.map((element) => element.textContent.replace(/\s+/g, " ").trim()));
export const focused = (page, selector) => page.evaluate((selector) => document.activeElement.matches(selector), selector);
export const status = (page) => page.textContent("[data-status]");
