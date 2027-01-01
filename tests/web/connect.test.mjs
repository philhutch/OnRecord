// The "Connect via MCP" guide (connect.html): only there with an address, its dialog, and copying.
import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import { json, launch, open } from "./harness.mjs";

let browser;
before(async () => { browser = await launch(); });
after(async () => { await browser.close(); });

const mcpUrl = "https://mcp.jordan.example/mcp";
const values = { mcpUrl, mcpName: "mcp-jordan-example" };
const silent = () => undefined;
const isOpen = (page) => page.$eval("dialog", (dialog) => dialog.open);

test("without an address there is no link and no dialog", async () => {
  const { context, page } = await open(browser, silent);
  assert.equal(await page.locator("dialog, [data-connect-open], .onrecord-footer").count(), 0);
  await context.close();
});

describe("the dialog", () => {
  for (const [how, options, prepare] of [
    ["with the browser's own button commands", {}, null],
    ["in a browser without them", {}, () => { delete HTMLButtonElement.prototype.commandForElement; }],
    ["without JavaScript", { javaScriptEnabled: false }, null],
  ]) {
    for (const path of ["/", "/resume/"]) {
      test(`opens and closes ${how} on ${path}`, async () => {
        const { context, page } = await open(browser, silent, { values, ...options });
        if (prepare) {
          await context.addInitScript(prepare);
        }
        await page.goto("https://jordan.example" + path);
        const title = page.getByRole("dialog", { name: "Connect via MCP" });
        const link = page.getByRole("button", { name: "Connect via MCP" });
        await link.press("Enter");
        await title.waitFor();
        // Escape and the Close button both close it, and the focus goes back to the link.
        await page.keyboard.press("Escape");
        await title.waitFor({ state: "hidden" });
        await link.click();
        await title.getByRole("button", { name: "Close" }).click();
        await title.waitFor({ state: "hidden" });
        if (options.javaScriptEnabled !== false) {
          assert.equal(await page.evaluate(() => document.activeElement.hasAttribute("data-connect-open")), true);
        }
        await context.close();
      });
    }
  }

  test("fits a phone, with 44 px controls and Close in view", async () => {
    const { context, page } = await open(browser, silent, { values, viewport: { width: 390, height: 664 }, hasTouch: true });
    await page.click("[data-connect-open]");
    await page.$$eval("dialog details", (all) => all.forEach((one) => { one.open = true; }));
    await page.$eval("dialog", (dialog) => dialog.scrollTo(0, dialog.scrollHeight));
    const found = await page.$eval("dialog", (dialog) => ({
      sideways: dialog.scrollWidth - dialog.clientWidth,
      page: document.documentElement.scrollWidth - window.innerWidth,
      small: [...dialog.querySelectorAll("button, summary")].filter((one) => one.getBoundingClientRect().height < 44).map((one) => one.textContent),
      close: dialog.querySelector("form button").getBoundingClientRect().top >= 0,
    }));
    assert.deepEqual(found, { sideways: 0, page: 0, small: [], close: true });
    await context.close();
  });
});

describe("copying", () => {
  test("each button copies its own text and says so", async () => {
    const { context, page } = await open(browser, silent, { values, permissions: ["clipboard-read", "clipboard-write"] });
    await page.click("[data-connect-open]");
    await page.$$eval("dialog details", (all) => all.forEach((one) => { one.open = true; }));
    const copied = async (name) => {
      await page.getByRole("button", { name }).click();
      const block = page.locator("[data-copy]", { has: page.getByRole("button", { name }) });
      await block.getByText("Copied.").waitFor();
      return page.evaluate(() => navigator.clipboard.readText());
    };
    assert.equal(await copied("Copy address"), mcpUrl);
    assert.equal(await copied("Copy command"), "claude mcp add --scope user --transport http mcp-jordan-example " + mcpUrl);
    assert.deepEqual(JSON.parse(await copied("Copy settings")), { mcpServers: { "mcp-jordan-example": { url: mcpUrl } } });
    await context.close();
  });

  test("says when it didn't work", async () => {
    const { context, page } = await open(browser, silent, { values });
    await page.evaluate(() => { navigator.clipboard.writeText = () => Promise.reject(new Error("no")); });
    await page.click("[data-connect-open]");
    await page.getByRole("button", { name: "Copy address" }).click();
    await page.getByText("Couldn't copy. Select the text instead.").waitFor();
    await context.close();
  });

  test("has no buttons where the browser can't copy", async () => {
    const { context, page } = await open(browser, silent, { values });
    await context.addInitScript(() => { Object.defineProperty(Navigator.prototype, "clipboard", { value: undefined }); });
    await page.reload();
    await page.click("[data-connect-open]");
    assert.equal(await page.locator("[data-copy-button]:visible").count(), 0);
    assert.equal(await isOpen(page), true);
    await context.close();
  });
});

test("the link leaves a chat and the paste box alone, and comes back with New chat", async () => {
  const answer = (route, request) => new URL(request.url()).pathname === "/chat"
    ? json(route, 200, { answer: "Yes.", conversationId: "c1", outcome: "Answered" }) : undefined;
  const { context, page } = await open(browser, answer, { values });
  const link = page.locator("[data-connect-open]");
  await page.click("[data-starters] [data-action=job-match]");
  assert.equal(await link.isVisible(), false);
  await page.click("[data-action=chat]");
  await page.fill("[data-question]", "Azure?");
  await page.click("[data-send]");
  await page.locator("[data-from=answer]").waitFor();
  assert.equal(await link.isVisible(), false);
  await page.click("[data-new-chat]");
  assert.equal(await link.isVisible(), true);
  await context.close();
});
