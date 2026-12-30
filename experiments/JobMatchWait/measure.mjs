// Measures the wait a visitor has: from pressing "Match posting" to the result on the page.
//   node measure.mjs <folder with node_modules> <evaluation suite> <lines in a posting> <how many postings> <number of the first>
import { createRequire } from "node:module";
import { readFile } from "node:fs/promises";

const [modules, suite, size, count, first] = process.argv.slice(2);
const { chromium } = createRequire(modules + "/")("playwright");
const lines = [...(await readFile(suite, "utf8")).matchAll(/^ {6}- \{ kind: \w+, text: (?:"([^"]*)"|'([^']*)'|([^,}]*))/gm)].map((m) => (m[1] ?? m[2] ?? m[3]).trim());
if (lines.length < 100) throw new Error(`Only ${lines.length} lines found`);

const browser = await chromium.launch();
const waits = [];
for (let i = Number(first); i < Number(first) + Number(count); i++) {
  // Every posting is another mix of the suite's lines.
  const picked = Array.from({ length: Number(size) }, (_, n) => lines[(i * 13 + n * 7) % lines.length]);
  if (new Set(picked).size !== picked.length) throw new Error("A line is in the posting twice");
  const context = await browser.newContext({ viewport: { width: 1000, height: 900 } });
  const page = await context.newPage();
  await page.goto("http://127.0.0.1:5098/");
  await page.click("[data-starters] [data-action=job-match]");
  await page.fill("[data-posting]", "Backend developer\n\nRequirements:\n" + picked.map((line) => "- " + line).join("\n"));
  const started = Date.now();
  await page.click("[data-match-posting]");
  await Promise.race([".onrecord-match", "[data-kind=error]"].map((at) => page.locator(at).waitFor({ timeout: 60000 })));
  const wait = (Date.now() - started) / 1000;
  const seen = await page.evaluate(() => ({
    rows: document.querySelectorAll(".onrecord-match [data-match-rows] > li").length,
    unread: document.querySelectorAll(".onrecord-match [data-match-unread]").length,
    picks: document.querySelectorAll(".onrecord-match [data-link]").length,
    looked: /AI points to related work/.test(document.querySelector(".onrecord-match")?.textContent ?? ""),
    error: document.querySelector("[data-kind=error]")?.textContent ?? null,
  }));
  waits.push({ wait, complete: seen.looked && seen.unread === 0 && seen.rows === picked.length });
  console.log(`WAIT ${size} lines, posting ${i}: ${wait.toFixed(1)} s, ${JSON.stringify(seen)}`);
  await context.close();
}
await browser.close();
const sorted = waits.map((w) => w.wait).sort((a, b) => a - b);
console.log(`SUM ${size} lines: ${waits.filter((w) => w.complete).length} of ${waits.length} with every line looked at. Half within ${sorted[Math.ceil(sorted.length / 2) - 1].toFixed(1)} s, slowest ${sorted.at(-1).toFixed(1)} s`);
