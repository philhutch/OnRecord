// Opens the chat log page (src/OnRecord.ChatLog) in Chromium at a made-up address, with the app's own Content Security Policy,
// and answers GET /api/chats from the test. The sign-in is tested in tests/OnRecord.ChatLog.Tests.
import { readFile } from "node:fs/promises";

const app = new URL("../../src/OnRecord.ChatLog/", import.meta.url);
const stylesheet = new URL("../../src/OnRecord.Infrastructure/Site/Templates/onrecord.css", import.meta.url);
export const ORIGIN = "https://log.jordan.example";
export const NOW = "2027-01-01T20:00:00Z";

const policy = (await readFile(new URL("SecurityHeaders.cs", app), "utf8"))
  .match(/ContentSecurityPolicy =\s*((?:"[^"]*"[\s+]*)+);/)[1].replace(/"[\s+]*"/g, "").replaceAll('"', "");

const files = {
  "/": [new URL("Page/index.html", app), "text/html"],
  "/chat-log.css": [new URL("Page/chat-log.css", app), "text/css"],
  "/chat-log.js": [new URL("Page/chat-log.js", app), "text/javascript"],
  "/onrecord.css": [stylesheet, "text/css"],
};

// api(route) answers GET /api/chats. options.hash is added to the address; the other options go to the browser context.
// seen holds every address that was asked for, and errors everything that the browser blocked or that threw.
export async function openLog(browser, api, { hash = "", ...options } = {}) {
  const context = await browser.newContext({ timezoneId: "America/Toronto", ...options });
  context.setDefaultTimeout(5000);
  const page = await context.newPage();
  await page.clock.setFixedTime(new Date(NOW));
  const seen = [];
  const errors = [];
  page.on("console", (message) => message.type() === "error" && errors.push(message.text()));
  page.on("pageerror", (error) => errors.push(String(error)));
  await context.route("**/*", async (route) => {
    const url = new URL(route.request().url());
    seen.push(url.href);
    if (url.pathname === "/api/chats") {
      return api(route);
    }
    const [file, contentType] = files[url.pathname] ?? [];
    return file
      ? route.fulfill({ contentType: contentType + "; charset=utf-8", headers: { "Content-Security-Policy": policy }, body: await readFile(file, "utf8") })
      : route.fulfill({ status: 404, body: "" });
  });
  await page.goto(ORIGIN + "/" + hash);
  return { context, page, seen, errors };
}

export const reply = (chats, reader = "Jordan Sample") => (route) => route.fulfill({
  contentType: "application/json",
  body: JSON.stringify({ reader, retentionDays: 90, chats }),
});

export const turn = (at, question, answer, more = {}) =>
  ({ at, question, answer, draft: null, lookups: ["check_question"], jobPosting: false, unanswered: false, ...more });

const posting = `Senior .NET Developer, Fabrikam

Requirements
- 5+ years of C# and .NET
- Azure
- Kafka
Nice to have
- Kubernetes`;

const chat = (number, source, ...turns) => ({ id: String(number).padStart(32, "0"), startedAt: turns[0].at, source, turns });

// Made-up chats with the made-up example person, newest first as the app sends them.
export const sample = [
  chat(1, "newsletter",
    turn("2027-01-01T15:42:00Z", "What has Jordan built on Azure?",
      "At Contoso, Jordan led the move of the order domain from a shared legacy database to Azure SQL over six months, while customers kept using the product. Want to hear how the older systems kept working?",
      { lookups: ["check_question", "find_evidence", "get_project"] }),
    turn("2027-01-01T15:44:00Z", "Yes, how did they keep working?",
      "Reporting systems that couldn't move yet kept reading from read-only projections in the legacy database.", { lookups: ["check_question", "get_project"] }),
    turn("2027-01-01T15:46:00Z", "Does Jordan speak at conferences?",
      "That isn't on record. Jordan is happy to answer directly at [email].", { lookups: ["check_question", "list_skills"], unanswered: true })),
  chat(2, "business-card",
    turn("2027-01-01T13:15:00Z", posting,
      "Found on record\n- 5+ years of C# and .NET: C#, .NET\n- Azure: Azure SQL\n\nNot on record by these words\n- Kafka\n- Nice to have: Kubernetes",
      { lookups: ["match_job_posting"], jobPosting: true }),
    turn("2027-01-01T13:17:00Z", "What is closest to Kafka?", "Jordan has worked with Azure Service Bus rather than Kafka. At Contoso, it carried order events to six services.")),
  chat(3, "newsletter",
    turn("2026-12-31T21:31:00Z", "Has Jordan led a team?", "Yes. Jordan led a team of four at Contoso."),
    turn("2026-12-31T21:33:00Z", "For how long?", "For about three years.")),
  chat(4, null,
    turn("2026-12-31T16:07:00Z", "¿Jordan tiene experiencia con SQL Server?", "Sí. En Contoso, Jordan diseñó las tablas de pedidos.",
      { draft: "Yes. At Contoso, Jordan designed the order tables.", lookups: ["check_question", "find_evidence"] })),
  chat(5, "business-card",
    turn("2026-12-30T19:20:00Z", "Does Jordan know Kubernetes?", "That isn't on record. Jordan is happy to answer directly at [email].", { unanswered: true })),
  chat(6, "newsletter", turn("2026-12-29T14:58:00Z", "Give me an example of a hard migration", "At Contoso, the order domain moved while customers kept using it.")),
  chat(7, null, turn("2026-12-29T12:12:00Z", "hi", "Hi! Ask me anything about Jordan's experience.", { lookups: [] })),
  chat(8, null, turn("2026-12-28T20:44:00Z", "How does Jordan handle sign-in for many tenants?", "With OpenID Connect, one issuer for each tenant.")),
];
