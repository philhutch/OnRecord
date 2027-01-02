// The chat log page: the list, a chat, search and filters, and what it says when there is nothing to show.
import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import { launch } from "./harness.mjs";
import { openLog, ORIGIN, reply, sample, turn } from "./log-harness.mjs";

let browser;
before(async () => { browser = await launch(); });
after(async () => { await browser.close(); });

const wide = { viewport: { width: 1200, height: 760 } };
const phone = { viewport: { width: 390, height: 760 } };
const items = "[data-list] a";
const firsts = (page) => page.$$eval(items, (links) => links.map((link) => link.firstElementChild.textContent));
const text = (page, selector) => page.locator(selector).innerText();
const noSideways = (page) => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth);

describe("the list", () => {
  test("shows each chat's first question, when it was in the reader's time zone, and where it came from", async () => {
    const { context, page, errors } = await openLog(browser, reply(sample), wide);
    await page.waitForSelector(items);
    assert.deepEqual(await page.$$eval(items, (links) => links.slice(0, 5).map((link) => [...link.children].map((part) => part.textContent))), [
      ["What has Jordan built on Azure?", "Today, 10:42 AM · 3 questions · newsletter · 1\u00a0unanswered"],
      ["Job posting: Senior .NET Developer, Fabrikam", "Today, 8:15 AM · 1 posting, 1 question · business-card"],
      ["Has Jordan led a team?", "Yesterday, 4:31 PM · 2 questions · newsletter"],
      ["¿Jordan tiene experiencia con SQL Server?", "Yesterday, 11:07 AM · 1 question"],
      ["Does Jordan know Kubernetes?", "Dec 30, 2:20 PM · 1 question · business-card · 1\u00a0unanswered"],
    ]);
    assert.equal(await text(page, "[data-count]"), "8 chats in the last 90 days, newest first");
    assert.equal(await text(page, "[data-reader]"), "Signed in as Jordan Sample");
    assert.deepEqual(errors, []);
    await context.close();
  });

  test("filters by unanswered, job postings and each source found in the chats", async () => {
    const { context, page } = await openLog(browser, reply(sample), wide);
    await page.waitForSelector(items);
    assert.deepEqual(await page.$$eval("[data-filter]", (chips) => chips.map((chip) => chip.textContent)),
      ["All", "Unanswered", "Job postings", "business-card", "newsletter"]);
    for (const [chip, expected] of [["Unanswered", [0, 4]], ["Job postings", [1]], ["newsletter", [0, 2, 5]], ["All", [0, 1, 2, 3, 4, 5, 6, 7]]]) {
      await page.getByRole("button", { name: chip, exact: true }).click();
      assert.equal(await page.locator("[data-filter][aria-pressed=true]").innerText(), chip);
      const all = ["What has", "Job posting", "Has Jordan", "¿Jordan", "Does Jordan", "Give me", "hi", "How does"];
      const shown = await firsts(page);
      assert.equal(shown.length, expected.length, chip);
      expected.forEach((index, place) => assert.ok(shown[place].startsWith(all[index]), chip + ": " + shown[place]));
    }
    await context.close();
  });

  test("searches questions, answers and drafts, without accents or capitals, and keeps the words in the page", async () => {
    const { context, page, seen } = await openLog(browser, reply(sample), wide);
    await page.waitForSelector(items);
    for (const [words, expected] of [["read-only PROJECTIONS", "What has"], ["diseno", "¿Jordan"], ["designed the order", "¿Jordan"], ["kafka", "Job posting"]]) {
      await page.fill("[data-search]", words);
      assert.deepEqual((await firsts(page)).map((first) => first.startsWith(expected)), [true], words);
      assert.equal(await text(page, "[data-count]"), "1 of 8 chats in the last 90 days, newest first");
    }
    await page.fill("[data-search]", "nothing like this");
    assert.equal(await text(page, "[data-note]"), "No chats match.");
    assert.equal(await page.locator("[data-chat]").isVisible(), false);
    assert.deepEqual(seen.filter((address) => /kafka|diseno|nothing/i.test(address)), []);
    assert.equal(page.url(), ORIGIN + "/");
    await context.close();
  });
});

describe("a chat", () => {
  test("leaves with its place in the list when a search or a filter leaves it out, and comes back with it", async () => {
    const { context, page } = await openLog(browser, reply(sample), wide);
    await page.click(items + ":has-text('Has Jordan led a team')");
    const opened = /^Thursday, December 31, 2026 at 4:31\sPM$/;
    await page.waitForFunction(() => /^Thursday/.test(document.querySelector("[data-when]").textContent));
    assert.match(await text(page, "[data-when]"), opened);

    await page.fill("[data-search]", "nothing like this");
    assert.equal(await page.locator("[data-chat]").isVisible(), false);
    await page.fill("[data-search]", "");
    assert.match(await text(page, "[data-when]"), opened);

    await page.getByRole("button", { name: "Job postings" }).click();
    assert.match(await text(page, "[data-when]"), /^Friday, January 1 at 8:15\sAM$/);
    assert.match(await page.locator(items + "[aria-current=true]").textContent(), /^Job posting/);
    await page.getByRole("button", { name: "newsletter" }).click();
    assert.match(await text(page, "[data-when]"), opened);
    await context.close();
  });

  test("shows every question and answer, the lookups, and what was unanswered", async () => {
    const { context, page } = await openLog(browser, reply(sample), wide);
    await page.waitForSelector(items);
    // The newest one is open beside the list from the start.
    assert.match(await text(page, "[data-when]"), /^Friday, January 1 at 10:42\sAM$/);
    assert.equal(await text(page, "[data-about]"), "3 questions in 4 minutes · came from newsletter · kept until April 1");
    assert.equal(await page.locator("[data-from=visitor]").count(), 3);
    const answers = page.locator("[data-from=answer]");
    assert.match(await answers.nth(0).innerText(), /Looked up: check_question, find_evidence, get_project$/);
    assert.match(await answers.nth(2).innerText(), /happy to answer directly at \[email\]\.[\s\S]*list_skills · Unanswered$/);
    await context.close();
  });

  test("shows a job posting folded up, and the draft behind a translated answer", async () => {
    const { context, page } = await openLog(browser, reply(sample), wide);
    await page.click(items + ":has-text('Senior .NET Developer')");
    const posting = page.locator("[data-from=visitor]").first();
    assert.equal(await posting.locator("details p").isVisible(), false);
    await posting.locator("summary").click();
    assert.match(await posting.locator("details p").innerText(), /- Kafka\nNice to have/);
    assert.match(await text(page, "[data-from=answer] >> nth=0"), /Found on record\n- 5\+ years[\s\S]*8:15\sAM$/);

    await page.click(items + ":has-text('SQL Server')");
    const answer = page.locator("[data-from=answer]");
    await answer.locator("summary").click();
    assert.equal(await answer.locator("details p").innerText(), "Yes. At Contoso, Jordan designed the order tables.");
    assert.match(await text(page, "[data-when]"), /^Thursday, December 31, 2026 at 11:07\sAM$/);
    await context.close();
  });

  test("shows what a visitor typed as text, never as part of the page", async () => {
    const attack = '<img src=x onerror="document.title=1"><script>document.title=2</script><b>bold</b> [a](javascript:alert(1))';
    const chats = [{ id: "a".repeat(32), startedAt: "2027-01-01T15:00:00Z", source: null, turns: [
      turn("2027-01-01T15:00:00Z", attack, attack, { draft: attack, lookups: [attack] }), turn("2027-01-01T15:01:00Z", attack, attack, { jobPosting: true })] }];
    const { context, page, seen, errors } = await openLog(browser, reply(chats, attack), wide);
    await page.waitForSelector(items);
    assert.equal(await page.locator("[data-from=visitor] p").first().innerText(), attack);
    assert.equal(await page.locator("[data-list], [data-turns], [data-reader]").locator("img, script, b, a[href^=javascript]").count(), 0);
    assert.equal(await page.title(), "Chat log");
    assert.equal(seen.length, 5);
    assert.deepEqual(errors, []);
    await context.close();
  });
});

describe("on a phone", () => {
  test("shows one part at a time, and Back returns to the same place in the list", async () => {
    const many = Array.from({ length: 40 }, (_, index) => ({ ...sample[2], id: String(index + 100).padStart(32, "0") }));
    const { context, page } = await openLog(browser, reply([...sample, ...many]), phone);
    const [list, chat] = [page.locator("[data-side]"), page.locator("[data-chat]")];
    await page.waitForSelector(items);
    assert.deepEqual([await list.isVisible(), await chat.isVisible()], [true, false]);

    const item = page.locator(items).nth(30);
    await item.scrollIntoViewIfNeeded();
    await item.click();
    await chat.waitFor();
    assert.equal(await list.isVisible(), false);
    assert.equal(await page.evaluate(() => [scrollY, document.activeElement.hasAttribute("data-when")].join()), "0,true");
    await page.goBack();
    await list.waitFor();
    assert.equal(await chat.isVisible(), false);
    assert.equal(await item.evaluate((link) => link === document.activeElement), true);
    await item.click();
    await page.click("[data-back]");
    await list.waitFor();
    assert.equal(await item.evaluate((link) => link === document.activeElement && link.getBoundingClientRect().top < innerHeight), true);
    await context.close();
  });

  for (const [name, viewport] of Object.entries({ "390 px": { width: 390, height: 760 }, "on its side": { width: 760, height: 390 }, "320 px": { width: 320, height: 568 } })) {
    test("fits with no sideways scrolling and controls that are easy to tap (" + name + ")", async () => {
      const long = { ...sample[0], id: "b".repeat(32), source: "a-rather-long-source-tag", turns: [turn(sample[0].startedAt, "x".repeat(300), "y".repeat(300))] };
      const { context, page } = await openLog(browser, reply([long, ...sample]), { viewport });
      await page.waitForSelector(items);
      assert.equal(await noSideways(page), true);
      for (const control of await page.locator("a:visible, button:visible, input:visible").all()) {
        assert.ok((await control.boundingBox()).height >= 44, await control.innerText());
      }
      await page.click(items);
      await page.locator("[data-back]").waitFor();
      assert.equal(await noSideways(page), true);
      assert.ok((await page.locator("[data-back]").boundingBox()).height >= 44);
      await context.close();
    });
  }
});

test("everything works by keyboard", async () => {
  const { context, page } = await openLog(browser, reply(sample), wide);
  await page.waitForSelector(items);
  await page.locator("[data-search]").focus();
  await page.keyboard.press("Tab");
  await page.keyboard.press("Tab");
  await page.keyboard.press("Space");
  assert.equal(await page.locator("[data-filter][aria-pressed=true]").innerText(), "Unanswered");
  for (let tab = 0; tab < 5; tab++) await page.keyboard.press("Tab");
  await page.keyboard.press("Enter");
  await page.waitForFunction(() => /^Wednesday, December 30/.test(document.querySelector("[data-when]").textContent));
  assert.match(await text(page, items + "[aria-current=true]"), /^Does Jordan know Kubernetes\?/);
  assert.notEqual(await page.evaluate(() => getComputedStyle(document.activeElement).outlineStyle), "none");
  await context.close();
});

describe("nothing to show", () => {
  test("says when there are no chats yet", async () => {
    const { context, page } = await openLog(browser, reply([]), wide);
    await page.waitForFunction(() => /^No chats yet/.test(document.querySelector("[data-note]").textContent));
    assert.equal(await page.locator("[data-search]").isVisible(), false);
    assert.equal(await page.locator("[data-chat]").isVisible(), false);
    await context.close();
  });

  test("says when the log can't be read, which never looks like an empty one, and tries again", async () => {
    let working = false;
    const { context, page } = await openLog(browser, (route) => working ? reply(sample)(route) : route.fulfill({ status: 503, body: "" }), wide);
    await page.waitForSelector("[data-note][data-kind=error]");
    assert.match(await text(page, "[data-note]"), /^The chats can't be read right now\./);
    working = true;
    await page.click("[data-again]");
    await page.waitForSelector(items);
    assert.equal(await page.locator("[data-again]").isVisible(), false);
    await context.close();
  });

  test("starts a new sign-in when the old one has ended, once", async () => {
    let signedIn = false;
    const { context, page, seen } = await openLog(browser, (route) => signedIn ? reply(sample)(route) : route.fulfill({ status: 401, body: "" }), wide);
    await page.waitForSelector("[data-note][data-kind=error]");
    assert.match(await text(page, "[data-note]"), /^You're signed out/);
    assert.equal(seen.filter((address) => address === ORIGIN + "/").length, 2);
    signedIn = true;
    await page.click("[data-again]");
    await page.waitForSelector(items);
    await context.close();
  });
});
