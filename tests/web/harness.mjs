// Loads the default landing page template in Chromium with chat.js and onrecord.css, at a made-up address, and
// answers the chat API's calls from the test. Nothing reaches the network.
import { readFile } from "node:fs/promises";
import { chromium } from "playwright";

const templates = new URL("../../src/OnRecord.Infrastructure/Site/Templates/", import.meta.url);
const ORIGIN = "https://jordan.example";

// The example person's values, enough to fill the template's placeholders.
const values = {
  apiBase: "",
  resumeHeader: '<header class="resume-header"><div><h1>Jordan Lee</h1><p>jordan@example.com</p></div></header>',
  resumeBody: '<section id="fabrikam"><h2>Experience</h2><p>Builds web apps at Fabrikam.</p></section>',
  availability: "Open to work",
  chatDays: "7",
  // The "Connect via MCP" guide, filled in only when a test gives mcpUrl.
  mcpUrl: "",
  mcpName: "mcp-jordan-example",
  chatKept: "for 7 days",
  email: "jordan@example.com",
  headline: "Senior software engineer",
  location: "Contoso City",
  logKept: "for 90 days",
  maxPostingLength: "8000",
  maxQuestionLength: "1000",
  name: "Jordan Lee",
  overview: '<article class="onrecord-overview" data-overview><h2>Jordan Lee</h2><p data-field="summary">Builds web apps at Fabrikam.</p></article>\n',
  photo: "",
  profileLinks: "",
  relatedWork: "off",
  root: "/",
  siteStylesheet: "",
};

export async function launch() {
  return chromium.launch();
}

function replace(template, values) {
  return template.replace(/\{\{(\w+)\}\}/g, (_, key) => {
    if (!(key in values)) {
      throw new Error("No test value for {{" + key + "}}");
    }
    return values[key];
  });
}

// Fills a page's template with the shared bar in it, marked for that page as the site builder does.
async function fill(name, page, extra) {
  const read = (file) => readFile(new URL(file, templates), "utf8");
  const all = { ...values, ...extra };
  const header = replace(await read("header.html"), all).replace(`data-nav="${page}"`, '$& aria-current="page"');
  const connect = all.mcpUrl ? replace(await read("connect.html"), all) : "";
  return replace(await read(name), { ...all, header, connect });
}

// Opens the landing page; its "Resume" link works too. api(route, request) answers every call to the chat API; return nothing to send a 404.
// The page's own files are served from the templates folder. options.query is added to the page address (for
// example "?from=newsletter"), options.values replaces the example person's values, and options.edit changes the page's HTML; the
// other options go to the browser context.
export async function open(browser, api, options = {}) {
  const { query = "", css = "", head = "", edit = (html) => html, values: extra = {}, ...contextOptions } = options;
  const context = await browser.newContext(contextOptions);
  const page = await context.newPage();
  const html = edit((await fill("index.html", "index", extra)).replace("</head>", () => head + "</head>"));
  await context.route(ORIGIN + "/**", async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === "/") {
      return route.fulfill({ contentType: "text/html", body: html });
    }
    if (url.pathname === "/resume/") {
      return route.fulfill({ contentType: "text/html", body: await fill("resume.html", "resume", extra) });
    }
    if (url.pathname.startsWith("/assets/")) {
      const name = url.pathname.slice("/assets/".length);
      const type = name.endsWith(".css") ? "text/css" : "text/javascript";
      const body = await readFile(new URL(name, templates), "utf8");
      return route.fulfill({ contentType: type, body: name === "onrecord.css" ? body + css : body });
    }
    const handled = await api(route, route.request());
    if (handled !== true) {
      await route.fulfill({ status: 404, contentType: "application/json", body: "{}" });
    }
    return undefined;
  });
  await page.goto(ORIGIN + "/" + query);
  return { context, page };
}

export function json(route, status, body) {
  return route.fulfill({ status, contentType: "application/json", body: JSON.stringify(body) }).then(() => true);
}

// A promise and the function that settles it, so a test can hold a call open.
export function gate() {
  let open;
  const promise = new Promise((resolve) => { open = resolve; });
  return { promise, open };
}

// Fails the test, rather than hanging it, when an expected call never comes.
export function within(promise, ms, what) {
  let timer;
  const timeout = new Promise((_, reject) => { timer = setTimeout(() => reject(new Error("No " + what + " within " + ms + " ms")), ms); });
  return Promise.race([promise, timeout]).finally(() => clearTimeout(timer));
}

// Records every text the status line shows, in order, so a test can count announcements.
export async function watchStatus(page) {
  await page.evaluate(() => {
    const status = document.querySelector("[data-status]");
    window.statusLog = [];
    new MutationObserver(() => window.statusLog.push(status.textContent))
      .observe(status, { childList: true, characterData: true, subtree: true });
  });
  return () => page.evaluate(() => window.statusLog.filter((text) => text !== ""));
}
