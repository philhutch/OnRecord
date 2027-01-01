import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import { gate, json, launch, open, watchStatus, within } from "./harness.mjs";

let browser;
before(async () => { browser = await launch(); });
after(async () => { await browser?.close(); });

const answer = (text, extra = {}) => ({ answer: text, conversationId: "c1", outcome: "Answered", ...extra });

async function ask(page, text) {
  await page.fill("[data-question]", text);
  await page.click("[data-send]");
}

describe("screen reader announcements", () => {
  test("each answer is announced from one hidden line, and the thread isn't a live region", async () => {
    let posts = 0;
    const { context, page } = await open(browser, (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        posts++;
        return json(route, 200, answer(posts === 1 ? "Jordan led a team of four at Fabrikam." : "Jordan used **Azure SQL** at Contoso."));
      }
      return undefined;
    });
    assert.equal(await page.getAttribute("[data-thread]", "aria-live"), "off");
    const announcer = page.locator("[data-announcer]");
    assert.equal(await announcer.getAttribute("aria-live"), "polite");

    await ask(page, "Has Jordan led a team?");
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent !== "");
    assert.equal(await announcer.textContent(), "Answer: Jordan led a team of four at Fabrikam.");

    await ask(page, "What has Jordan built on Azure?");
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent.includes("Azure"));
    assert.equal(await announcer.textContent(), "Answer: Jordan used Azure SQL at Contoso.");
    assert.equal(await page.locator("[data-announcer]").count(), 1);
    await context.close();
  });

  test("the same answer twice is announced twice, and New chat clears the line", async () => {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat" ? json(route, 200, answer("Yes.")) : undefined);
    await page.evaluate(() => {
      window.announced = [];
      const line = document.querySelector("[data-announcer]");
      new MutationObserver(() => { if (line.textContent) { window.announced.push(line.textContent); } })
        .observe(line, { childList: true, characterData: true, subtree: true });
    });
    await ask(page, "Has Jordan led a team?");
    await page.waitForFunction(() => window.announced.length === 1);
    await ask(page, "Has Jordan led a team?");
    await page.waitForFunction(() => window.announced.length === 2);
    assert.deepEqual(await page.evaluate(() => window.announced), ["Answer: Yes.", "Answer: Yes."]);

    await page.click("[data-new-chat]");
    assert.equal(await page.textContent("[data-announcer]"), "");
    await context.close();
  });
});

describe("screen reader announcements, overview", () => {
  test("the overview chip announces the card, with list items and blocks kept apart", async () => {
    const { context, page } = await open(browser, () => undefined);
    await page.evaluate(() => {
      // Markup as the site builder writes it: list items with no space between them, separators from CSS.
      const card = document.querySelector("[data-static-overview] [data-overview]");
      card.insertAdjacentHTML("beforeend", '<section data-field="coreSkills"><h3>Core skills</h3><ul class="onrecord-skill-list"><li style="display: none">Hidden</li><li>C#</li><li>.NET</li><li>Azure SQL</li></ul></section>'
        + '<ul class="onrecord-highlights"><li>Led the migration.</li>\n<li>Added sign-in.</li></ul>');
    });
    await page.click("[data-action=overview]");
    const announcer = page.locator("[data-announcer]");
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent !== "");
    assert.equal(await announcer.textContent(),
      "Overview: Jordan Lee Builds web apps at Fabrikam. Core skills C#; .NET; Azure SQL Led the migration.; Added sign-in.");
    // In the page's main area, not stray text outside every landmark.
    assert.equal(await announcer.evaluate((line) => !!line.closest("main")), true);
    await context.close();
  });

  test("a new question clears an announcement still on its way", async () => {
    const answered = gate();
    const { context, page } = await open(browser, async (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        await answered.promise;
        return json(route, 503, {});
      }
      return undefined;
    });
    await page.click("[data-action=overview]");
    // Within the announcement's 100 ms delay.
    await ask(page, "Has Jordan led a team?");
    await page.waitForTimeout(300);
    assert.equal(await page.textContent("[data-announcer]"), "");
    answered.open();
    await page.locator("[data-status][data-kind=error]").waitFor();
    assert.equal(await page.textContent("[data-announcer]"), "");
    await context.close();
  });
});

describe("waiting and status", () => {
  test("announces the wait once, even when the API asks for the human check", async () => {
    let posts = 0;
    const { context, page } = await open(browser, async (route, request) => {
      const path = new URL(request.url()).pathname;
      if (path === "/chat") {
        posts++;
        if (posts === 1) {
          return json(route, 401, { answer: "" });
        }
        await new Promise((resolve) => setTimeout(resolve, 200));
        return json(route, 200, answer("Jordan led a team of four at Fabrikam."));
      }
      if (path === "/chat/challenge") {
        // salt "s" + 0 hashes to this, so the puzzle is solved at once.
        return json(route, 200, {
          algorithm: "SHA-256",
          challenge: "ec18eac8d758b1eba52d3c10d39adc6dd9806472cb4ae069635d383d9086a513",
          salt: "s", maxnumber: 10, signature: "sig",
        });
      }
      if (path === "/chat/session") {
        return json(route, 200, { token: "t1", expiresAt: new Date(Date.now() + 3600000).toISOString() });
      }
      return undefined;
    });
    const statuses = await watchStatus(page);
    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-from=answer]").waitFor();

    assert.equal(posts, 2);
    assert.deepEqual(await statuses(), ["Checking Jordan Lee's record…"]);
    assert.equal(await page.textContent("[data-status]"), "");
    await context.close();
  });

  test("New chat during the human check leaves the new chat clear", async () => {
    // The warm-up on focus finds the check off; the first POST answers 401, so the retry asks for a second
    // challenge, which is held until after New chat.
    const challenge = gate();
    const retryAsked = gate();
    let challenges = 0;
    let posts = 0;
    const { context, page } = await open(browser, async (route, request) => {
      const path = new URL(request.url()).pathname;
      if (path === "/chat") {
        posts++;
        return json(route, 401, { answer: "" });
      }
      if (path === "/chat/challenge") {
        challenges++;
        if (challenges > 1) {
          retryAsked.open();
          await challenge.promise;
        }
        return json(route, 404, {});
      }
      return undefined;
    });
    // A site's beforeSend hook must not run for a question that New chat has dropped.
    await page.evaluate(() => {
      window.hookCalls = 0;
      window.OnRecordChat.on("beforeSend", () => { window.hookCalls++; });
    });
    const isChallenge = (request) => new URL(request.url()).pathname === "/chat/challenge";
    const warmUp = page.waitForRequest(isChallenge, { timeout: 5000 });
    await page.focus("[data-question]");
    await warmUp;
    await page.waitForFunction(() => sessionStorage.getItem("onrecord-human-check:https://jordan.example/") === "off");

    await ask(page, "Has Jordan led a team?");
    await within(retryAsked.promise, 5000, "the retry's challenge");
    assert.equal(posts, 1);
    assert.equal(challenges, 2);
    assert.equal(await page.textContent("[data-status]"), "Checking Jordan Lee's record…");

    await page.click("[data-new-chat]");
    challenge.open();
    // Give the old question every chance to write to the page or send again.
    await page.waitForTimeout(300);

    assert.equal(posts, 1);
    assert.equal(await page.evaluate(() => window.hookCalls), 1);
    assert.equal(await page.textContent("[data-status]"), "Chat cleared. Undo");
    assert.equal(await page.locator("[data-thread] [data-message]").count(), 0);
    assert.equal(await page.getAttribute("[data-chat]", "data-state"), "landing");
    assert.equal(await page.isDisabled("[data-send]"), false);
    await context.close();
  });

  test("an error says so once and puts the question back in the box", async () => {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat" ? json(route, 503, {}) : undefined);
    const statuses = await watchStatus(page);
    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-status][data-kind=error]").waitFor();

    const shown = await statuses();
    assert.equal(shown.length, 2);
    assert.equal(shown[0], "Checking Jordan Lee's record…");
    assert.match(shown[1], /Your question is still in the box/);
    assert.equal(await page.inputValue("[data-question]"), "Has Jordan led a team?");
    assert.equal(await page.locator("[data-thread] [data-message]").count(), 0);
    await context.close();
  });
});

describe("showing the question and the answer", () => {
  const long = Array(9).fill("Jordan led a team of four at Fabrikam. ".repeat(6)).join("\n\n");

  // A page whose answers wait until the test releases them, one gate per question.
  async function held(options) {
    const gates = [];
    let queued = gate();
    const opened = await open(browser, async (route, request) => {
      if (new URL(request.url()).pathname !== "/chat") {
        return undefined;
      }
      const held = gate();
      gates.push(held);
      queued.open();
      const body = await held.promise;
      return json(route, body ? 200 : 503, body || {});
    }, options);
    const release = async (body) => {
      await within(queued.promise, 5000, "question sent to the API");
      gates.shift().open(body);
      if (!gates.length) {
        queued = gate();
      }
    };
    return { ...opened, release };
  }

  // Where the last question and the ask box are, once scrolling and movements have settled.
  async function settled(page) {
    let previous;
    for (let i = 0; i < 100; i++) {
      const now = await page.evaluate(() => {
        const box = (element) => element.getBoundingClientRect();
        const pending = document.querySelector("[data-pending]");
        return {
          scroll: Math.round(window.scrollY),
          question: Math.round(box([...document.querySelectorAll("[data-from=visitor]")].at(-1)).top),
          pending: pending && Math.round(box(pending).top),
          composer: Math.round(box(document.querySelector("[data-composer]")).top),
          bar: Math.round(box(document.querySelector(".onrecord-bar")).bottom),
        };
      });
      if (JSON.stringify(now) === JSON.stringify(previous)) {
        return now;
      }
      previous = now;
      await page.waitForTimeout(100);
    }
    throw new Error("The page never settled");
  }

  for (const [name, viewport] of [["desktop", { width: 1280, height: 800 }], ["phone", { width: 390, height: 844 }]]) {
    test("the question shows at once and the page stays put when the answer arrives (" + name + ")", async () => {
      const { context, page, release } = await held({ viewport });
      for (const text of [long, "Yes.", long]) {
        await ask(page, "Has Jordan led a team?");
        const waiting = await settled(page);
        assert.ok(waiting.question >= waiting.bar && waiting.question < 150, "question at " + waiting.question);
        assert.ok(waiting.pending > waiting.question && waiting.pending < waiting.composer, "waiting message at " + waiting.pending);

        const answers = await page.locator("[data-from=answer]").count();
        await release(answer(text));
        await page.locator("[data-from=answer]").nth(answers).waitFor();
        const { pending, ...answered } = await settled(page);
        assert.equal(pending, null);
        assert.deepEqual(answered, { scroll: waiting.scroll, question: waiting.question, composer: waiting.composer, bar: waiting.bar });
      }
      await context.close();
    });
  }

  // A phone on its side, where the bar scrolls away, and a small phone, where it stays.
  for (const [name, viewport, stays] of [["on its side", { width: 667, height: 375 }, false], ["upright", { width: 360, height: 560 }, true]]) {
    test("a long question on a small phone " + name + " leaves the wait and the answer's first line in view", async () => {
      const { context, page, release } = await held({ viewport });
      assert.equal(await page.$eval(".onrecord-bar", (bar) => getComputedStyle(bar).position), stays ? "sticky" : "static");
      // The first line of the element, against the bar (or the top of the window) and the ask box.
      const visible = (selector) => page.evaluate((selector) => {
        const top = [...document.querySelectorAll(selector)].at(-1).getBoundingClientRect().top;
        const bar = document.querySelector(".onrecord-bar").getBoundingClientRect().bottom;
        return top >= Math.max(0, bar) && top + 24 <= document.querySelector("[data-composer]").getBoundingClientRect().top;
      }, selector);
      for (let turn = 0; turn < 3; turn++) {
        await ask(page, Array(5).fill("Where?").join("\n"));
        await settled(page);
        assert.ok(await visible("[data-pending]"), "waiting message, turn " + turn);
        await release(answer(turn === 1 ? "Yes." : long));
        await page.locator("[data-from=answer]").nth(turn).waitFor();
        await settled(page);
        assert.ok(await visible("[data-from=answer]"), "answer, turn " + turn);
      }
      await context.close();
    });
  }

  test("a visitor who scrolls away while waiting isn't pulled back", async () => {
    const { context, page, release } = await held();
    await ask(page, "Has Jordan led a team?");
    await release(answer(long));
    await page.locator("[data-from=answer]").waitFor();
    await ask(page, "Where?");
    await settled(page);
    await page.evaluate(() => window.scrollTo({ top: 0 }));
    await release(answer(long));
    await page.locator("[data-from=answer]").nth(1).waitFor();
    assert.equal((await settled(page)).scroll, 0);
    await context.close();
  });

  test("an error and New chat both clear the waiting message", async () => {
    const { context, page, release } = await held();
    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-pending]").waitFor();
    await release(null);
    await page.locator("[data-status][data-kind=error]").waitFor();
    assert.equal(await page.locator("[data-pending]").count(), 0);

    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-pending]").waitFor();
    await page.click("[data-new-chat]");
    assert.equal(await page.locator("[data-pending]").count(), 0);
    await context.close();
  });

  test("the waiting message is hidden from screen readers, which hear the status line", async () => {
    const { context, page } = await held();
    await ask(page, "Has Jordan led a team?");
    assert.equal(await page.getAttribute("[data-pending]", "aria-hidden"), "true");
    assert.equal(await page.textContent("[data-status]"), "Checking Jordan Lee's record…");
    await context.close();
  });

  test("on touch screens a starter chip doesn't focus the ask box, which would open the keyboard", async () => {
    const { context, page } = await held({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    await page.focus("[data-starters] [data-ask]");
    await page.tap("[data-starters] [data-ask]");
    await page.locator("[data-pending]").waitFor();
    assert.equal(await page.evaluate(() => document.activeElement.hasAttribute("data-thread")), true);
    assert.equal(await page.$eval("[data-thread]", (thread) => getComputedStyle(thread).outlineStyle), "none");
    await context.close();
  });

  test("copying the chat while waiting still says so", async () => {
    const { context, page } = await held({ permissions: ["clipboard-read", "clipboard-write"] });
    await ask(page, "Has Jordan led a team?");
    const height = () => page.$eval("[data-status]", (status) => status.getBoundingClientRect().height);
    assert.equal(await height(), 1);
    await page.click("[data-copy-chat]");
    await page.waitForFunction(() => document.querySelector("[data-status]").textContent === "Chat copied.");
    assert.ok(await height() > 10);
    await context.close();
  });

  test("the ask box glides when a chat starts, not when a long question is sent within one", async () => {
    const { context, page, release } = await held({ reducedMotion: "no-preference" });
    const glides = () => page.evaluate(() => {
      document.querySelector("[data-send]").click();
      return document.querySelector("[data-composer]").getAnimations().length;
    });
    const lines = Array(8).fill("Has Jordan led a team?").join("\n");
    await page.fill("[data-question]", lines);
    assert.equal(await glides(), 1);
    await release(answer("Yes."));
    await page.locator("[data-from=answer]").waitFor();
    await settled(page);
    await page.fill("[data-question]", lines);
    assert.equal(await glides(), 0);
    await context.close();
  });

  test("motion follows the device's setting and the stylesheet's", async () => {
    const moving = async (options, css) => {
      const { context, page } = await held(options);
      if (css) {
        await page.addStyleTag({ content: css });
      }
      const count = await page.evaluate(() => {
        document.querySelector("[data-starters] [data-ask]").click();
        return document.getAnimations().filter((a) => a.effect.getComputedTiming().duration > 0).length;
      });
      const shown = await page.locator("[data-pending]").count();
      await context.close();
      assert.equal(shown, 1);
      return count;
    };
    assert.ok(await moving({ reducedMotion: "no-preference" }) > 0);
    assert.equal(await moving({ reducedMotion: "reduce" }), 0);
    // A site's own speed doesn't bring motion back for a visitor who asked for less.
    assert.equal(await moving({ reducedMotion: "reduce" }, ":root { --onrecord-motion-time: 300ms; }"), 0);
    assert.equal(await moving({ reducedMotion: "no-preference" }, ":root { --onrecord-motion-time: 0s; }"), 0);
  });
});

describe("moving between pages", () => {
  // Records, on each page, whether it was revealed with a transition, how long that ran and the chat's state then.
  async function visit(options) {
    const opened = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat" ? json(route, 200, answer("Yes.")) : undefined, options);
    await opened.context.addInitScript(() => {
      window.addEventListener("pagereveal", (event) => {
        window.revealed = event.viewTransition ? event.viewTransition.ready.then(() => ({
          longest: Math.max(0, ...document.getAnimations()
            .filter((a) => (a.effect.pseudoElement || "").startsWith("::view-transition"))
            .map((a) => a.effect.getComputedTiming().duration)),
          state: document.querySelector("[data-chat]")?.dataset.state,
        })) : null;
      });
    });
    return opened;
  }

  async function follow(page, link, path) {
    await page.click(link);
    await page.waitForURL("**" + path);
    await page.waitForFunction(() => window.revealed !== undefined);
    return page.evaluate(() => window.revealed);
  }

  test("the resume opens and the chat comes back with a short transition", async () => {
    const { context, page } = await visit({ reducedMotion: "no-preference" });
    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-from=answer]").waitFor();
    assert.equal((await follow(page, "[href='/resume/']", "/resume/")).longest, 220);
    const back = await follow(page, "[data-nav=index]", "/");
    assert.equal(back.longest, 220);
    // The saved chat is already there, so the landing page doesn't flash first.
    assert.equal(back.state, "thread");
    await context.close();
  });

  test("a question asked before a site's deferred script has loaded waits for its beforeSend hook", async () => {
    const script = gate();
    let hold = false;
    let posts = 0;
    const { context, page } = await open(browser, async (route, request) => {
      const path = new URL(request.url()).pathname;
      if (path === "/site.js") {
        if (hold) {
          await script.promise;
        }
        await route.fulfill({
          contentType: "text/javascript",
          body: 'OnRecordChat.on("beforeSend", () => { throw new Error("Sending is off."); });',
        });
        return true;
      }
      if (path === "/chat") {
        posts++;
        return json(route, 200, answer("Yes."));
      }
      return undefined;
    }, { reducedMotion: "no-preference", head: '<script src="/site.js" defer></script>' });
    await page.click("[href='/resume/']");
    await page.waitForURL("**/resume/");
    hold = true;
    await page.click("[data-nav=index]", { noWaitAfter: true });
    await page.waitForURL("**/", { waitUntil: "commit" });
    // The chat is usable, and shows the question, while the script is still on its way.
    await page.locator("[data-starters] [data-ask]").first().click();
    await page.locator("[data-pending]").waitFor();
    assert.equal(await page.evaluate(() => document.readyState), "interactive");
    await page.waitForTimeout(200);
    assert.equal(posts, 0);
    script.open();
    await page.waitForFunction(() => document.querySelector("[data-status]").textContent.includes("Sending is off."));
    assert.equal(posts, 0);
    await context.close();
  });

  test("there is none when the device asks for reduced motion, or the site sets the speed to 0s", async () => {
    const reduced = await visit({ reducedMotion: "reduce" });
    assert.equal(await follow(reduced.page, "[href='/resume/']", "/resume/"), null);
    await reduced.context.close();
    const off = await visit({ reducedMotion: "no-preference", css: ":root { --onrecord-motion-time: 0s; }" });
    assert.equal((await follow(off.page, "[href='/resume/']", "/resume/")).longest, 0);
    await off.context.close();
  });
});

describe("typing", () => {
  test("Enter while an input method is composing doesn't send", async () => {
    let posts = 0;
    const { context, page } = await open(browser, (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        posts++;
        return json(route, 200, answer("Yes."));
      }
      return undefined;
    });
    await page.fill("[data-question]", "かな");
    // Safari reports the Enter that ends a composition with keyCode 229 and isComposing false.
    await page.$eval("[data-question]", (box) => {
      const event = new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true });
      Object.defineProperty(event, "keyCode", { value: 229 });
      box.dispatchEvent(event);
      box.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true, isComposing: true }));
    });
    await page.waitForTimeout(200);
    assert.equal(posts, 0);

    await page.press("[data-question]", "Enter");
    await page.locator("[data-from=answer]").waitFor();
    assert.equal(posts, 1);
    await context.close();
  });
});

describe("theme", () => {
  test("going back to the device's theme forgets the choice, in this tab and the others", async () => {
    const { context, page } = await open(browser, () => undefined, { colorScheme: "light" });
    const other = await context.newPage();
    await other.goto(page.url());
    const toggle = ".onrecord-header-button[data-theme-toggle]";

    await page.click(toggle);
    assert.equal(await page.getAttribute("html", "data-theme"), "dark");
    assert.equal(await page.getAttribute(toggle, "aria-pressed"), "true");
    await other.waitForFunction(() => document.documentElement.getAttribute("data-theme") === "dark");
    assert.equal(await other.getAttribute(toggle, "aria-pressed"), "true");

    await page.click(toggle);
    assert.equal(await page.getAttribute("html", "data-theme"), null);
    assert.equal(await page.evaluate(() => localStorage.getItem("onrecord-theme")), null);
    assert.equal(await page.getAttribute(toggle, "aria-pressed"), "false");
    await other.waitForFunction(() => !document.documentElement.hasAttribute("data-theme"));
    assert.equal(await other.getAttribute(toggle, "aria-pressed"), "false");
    await context.close();
  });

  test("the toggle still works when storage is blocked", async () => {
    const { context, page } = await open(browser, () => undefined, { colorScheme: "light" });
    await context.addInitScript(() => {
      Object.defineProperty(window, "localStorage", { get() { throw new Error("blocked"); } });
      Object.defineProperty(window, "sessionStorage", { get() { throw new Error("blocked"); } });
    });
    await page.reload();
    await page.click(".onrecord-header-button[data-theme-toggle]");
    assert.equal(await page.getAttribute("html", "data-theme"), "dark");
    await page.click(".onrecord-header-button[data-theme-toggle]");
    assert.equal(await page.getAttribute("html", "data-theme"), null);
    await context.close();
  });
});

describe("answer Markdown", () => {
  async function render(text) {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat" ? json(route, 200, answer(text)) : undefined);
    await ask(page, "Tell me about Jordan");
    const element = page.locator("[data-from=answer]");
    await element.waitFor();
    return { context, page, element };
  }

  test("headings, lists, emphasis, code and links", async () => {
    const { context, element } = await render(
      "## At Fabrikam\nJordan built **two** *web* apps with `C#`.\n\n3. Northwind\n4. Contoso\n\n- See [the resume](https://jordan.example/resume/)");
    assert.equal(await element.locator("h3[data-answer-heading]").textContent(), "At Fabrikam");
    assert.equal(await element.locator("strong").textContent(), "two");
    assert.equal(await element.locator("em").textContent(), "web");
    assert.equal(await element.locator("code").textContent(), "C#");
    assert.equal(await element.locator("ol").getAttribute("start"), "3");
    assert.equal(await element.locator("ol li").count(), 2);
    assert.equal(await element.locator("ul a").getAttribute("href"), "https://jordan.example/resume/");
    await context.close();
  });

  test("raw HTML stays text and only web and mail addresses become links", async () => {
    const { context, element } = await render(
      '<img src=x onerror="window.hacked=1"> [click](javascript:alert(1)) [inner https://contoso.example](https://fabrikam.example)');
    assert.equal(await element.locator("img").count(), 0);
    assert.match(await element.textContent(), /<img src=x/);
    const links = element.locator("a");
    assert.equal(await links.count(), 1);
    assert.equal(await links.first().getAttribute("href"), "https://fabrikam.example");
    assert.equal(await element.locator("a a").count(), 0);
    assert.equal(await element.evaluate(() => window.hacked), undefined);
    await context.close();
  });

  test("a list keeps its distance from the sentence before it", async () => {
    const list = "- **Orders:** Moved to Azure SQL.\n- **Reports:** Stayed in the old database.";
    const texts = [
      "Jordan moved two parts.\n\n" + list,
      "Jordan moved two parts.\n" + list,
      "Jordan moved two parts.\n\n" + list + "\n\nBoth took five months.",
    ];
    for (const text of texts) {
      const { context, element } = await render(text);
      const gap = await element.locator("[data-answer-list]").evaluate((items) =>
        items.getBoundingClientRect().top - items.previousElementSibling.getBoundingClientRect().bottom);
      assert.equal(Math.round(gap), 8, JSON.stringify(text));
      await context.close();
    }
  });
});

describe("contrast themes and right to left", () => {
  test("filled buttons keep a border when colours are forced", async () => {
    const { context, page } = await open(browser, () => undefined, { forcedColors: "active" });
    const width = (selector) => page.$eval(selector, (element) => getComputedStyle(element).borderTopWidth);
    assert.equal(await width("[data-send]"), "1px");
    assert.equal(await width("[data-action=overview]"), "2px");
    assert.equal(await width("[data-ask]"), "1px");
    await context.close();
  });

  test("separators and the visitor's bubble follow the text direction", async () => {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat" ? json(route, 200, answer("Yes.")) : undefined);
    await page.evaluate(() => document.documentElement.setAttribute("dir", "rtl"));
    const meta = await page.$eval(".onrecord-intro .onrecord-meta", (line) => {
      const style = getComputedStyle(line);
      const fields = [...line.children].map((field) => field.getBoundingClientRect());
      return { clip: style.clipPath, right: parseFloat(style.right), firstRight: fields[0].right, secondRight: fields[1].right };
    });
    assert.match(meta.clip, /^inset\(-6px 1\.1em -6px -6px\)$|^inset\(-6px [\d.]+px -6px -6px\)$/);
    // The logical shift towards the start of the line moves it right, not left.
    assert.ok(meta.right < 0);
    // Right to left, the first field sits furthest right.
    assert.ok(meta.firstRight > meta.secondRight);

    await ask(page, "Has Jordan led a team?");
    await page.locator("[data-from=answer]").waitFor();
    const radius = await page.$eval("[data-from=visitor]", (bubble) => getComputedStyle(bubble).borderBottomLeftRadius);
    assert.equal(radius, "4px");
    await context.close();
  });
});

describe("link source tag", () => {
  async function bodies(query) {
    const sent = [];
    const { context, page } = await open(browser, async (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        sent.push(request.postDataJSON());
        return json(route, 200, answer("Jordan works at Fabrikam."));
      }
      return undefined;
    }, { query });
    await ask(page, "Where does Jordan work?");
    await page.locator("[data-from=answer]").first().waitFor();
    await ask(page, "Since when?");
    await page.locator("[data-from=answer]").nth(1).waitFor();
    await context.close();
    return sent;
  }

  test("sends ?from= with the first question of a chat only", async () => {
    const sent = await bodies("?from=Newsletter");
    assert.equal(sent.length, 2);
    assert.equal(sent[0].source, "newsletter");
    assert.equal(sent[0].conversationId, null);
    assert.equal("source" in sent[1], false);
    assert.equal(sent[1].conversationId, "c1");
  });

  test("sends no part of the page address to the API, even through the Referer header", async () => {
    const calls = [];
    let posts = 0;
    const { context, page } = await open(browser, async (route, request) => {
      const path = new URL(request.url()).pathname;
      if (path.startsWith("/chat")) {
        calls.push({ path, referer: await request.headerValue("referer"), body: request.postData() || "" });
      }
      if (path === "/chat") {
        posts++;
        return posts === 1 ? json(route, 401, { answer: "" }) : json(route, 200, answer("Jordan works at Fabrikam."));
      }
      if (path === "/chat/challenge") {
        // salt "s" + 0 hashes to this, so the puzzle is solved at once.
        return json(route, 200, {
          algorithm: "SHA-256",
          challenge: "ec18eac8d758b1eba52d3c10d39adc6dd9806472cb4ae069635d383d9086a513",
          salt: "s", maxnumber: 10, signature: "sig",
        });
      }
      if (path === "/chat/session") {
        return json(route, 200, { token: "t1", expiresAt: new Date(Date.now() + 3600000).toISOString() });
      }
      return undefined;
    }, { query: "?from=not%20a%20tag&other=contoso" });
    await ask(page, "Where does Jordan work?");
    await page.locator("[data-from=answer]").waitFor();
    await context.close();

    assert.deepEqual([...new Set(calls.map((c) => c.path))].sort(), ["/chat", "/chat/challenge", "/chat/session"]);
    for (const call of calls) {
      assert.equal(call.referer, null, call.path + " sent a Referer");
      assert.ok(!call.body.includes("contoso") && !call.body.includes("not a tag"), call.path + " sent the address");
    }
  });

  test("sends no source without ?from= or with one that isn't a tag", async () => {
    for (const query of ["", "?from=", "?from=" + "a".repeat(25), "?from=" + encodeURIComponent("hi there"), "?ref=newsletter"]) {
      const sent = await bodies(query);
      assert.equal("source" in sent[0], false, "query " + JSON.stringify(query));
    }
  });
});

describe("answer language and text direction", () => {
  test("marks foreign-language answers and suggestions with lang, preserves it on reload, and keeps paragraphs direct children", async () => {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat"
        ? json(route, 200, answer("Oui, Jordan a utilisé Azure SQL.", {
          language: "fr",
          suggestions: ["En quoi consistait la migration ?"],
        }))
        : undefined);

    await ask(page, "Jordan a-t-il utilisé Azure SQL ?");
    const message = page.locator("[data-from=answer]");
    await message.waitFor();

    const inspect = () => message.evaluate((el) => {
      const label = el.querySelector(".onrecord-visually-hidden");
      const p = el.querySelector(":scope > p");
      const chip = el.querySelector("[data-suggestions] button");
      return {
        labelLang: label?.getAttribute("lang"),
        pLang: p?.getAttribute("lang"),
        pDir: p?.getAttribute("dir"),
        chipLang: chip?.getAttribute("lang"),
        chipDir: chip?.getAttribute("dir"),
      };
    });

    assert.deepEqual(await inspect(), {
      labelLang: null,
      pLang: "fr",
      pDir: null,
      chipLang: "fr",
      chipDir: null,
    });

    await page.reload();
    await message.waitFor();
    assert.deepEqual(await inspect(), {
      labelLang: null,
      pLang: "fr",
      pDir: null,
      chipLang: "fr",
      chipDir: null,
    });
    await context.close();
  });

  test("sets dir=rtl for right-to-left answers and omits lang/dir for same-language answers", async () => {
    let posts = 0;
    const { context, page } = await open(browser, (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        posts++;
        return json(route, 200, posts === 1
          ? answer("نعم، عمل جوردان مع Azure SQL.", { language: "ar", suggestions: ["ما تفاصيل المشروع؟"] })
          : answer("Yes, Jordan worked with Azure SQL.", { language: "en", suggestions: ["Tell me more?"] }));
      }
      return undefined;
    });

    await ask(page, "هل عمل جوردان مع Azure SQL؟");
    await page.locator("[data-from=answer]").first().waitFor();
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent !== "");
    const rtl = await page.locator("[data-from=answer]").first().evaluate((el) => ({
      pLang: el.querySelector(":scope > p")?.getAttribute("lang"),
      pDir: el.querySelector(":scope > p")?.getAttribute("dir"),
      chipLang: el.querySelector("[data-suggestions] button")?.getAttribute("lang"),
      chipDir: el.querySelector("[data-suggestions] button")?.getAttribute("dir"),
    }));
    assert.deepEqual(rtl, { pLang: "ar", pDir: "rtl", chipLang: "ar", chipDir: "rtl" });

    // Screen reader announcer wraps translated reply text with its language and direction.
    const rtlAnnouncer = await page.$eval("[data-announcer]", (el) => ({
      text: el.textContent,
      spanLang: el.querySelector("span")?.getAttribute("lang"),
      spanDir: el.querySelector("span")?.getAttribute("dir"),
    }));
    assert.deepEqual(rtlAnnouncer, {
      text: "Answer: نعم، عمل جوردان مع Azure SQL.",
      spanLang: "ar",
      spanDir: "rtl",
    });

    await ask(page, "Has Jordan used Azure SQL?");
    await page.locator("[data-from=answer]").nth(1).waitFor();
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent.includes("Yes, Jordan"));
    const same = await page.locator("[data-from=answer]").nth(1).evaluate((el) => ({
      pLang: el.querySelector(":scope > p")?.getAttribute("lang"),
      pDir: el.querySelector(":scope > p")?.getAttribute("dir"),
      chipLang: el.querySelector("[data-suggestions] button")?.getAttribute("lang"),
      chipDir: el.querySelector("[data-suggestions] button")?.getAttribute("dir"),
    }));
    assert.deepEqual(same, { pLang: null, pDir: null, chipLang: null, chipDir: null });

    // Next same-language announcement resets cleanly with no lingering foreign span.
    const sameAnnouncer = await page.$eval("[data-announcer]", (el) => ({
      text: el.textContent,
      hasSpan: !!el.querySelector("span"),
    }));
    assert.deepEqual(sameAnnouncer, {
      text: "Answer: Yes, Jordan worked with Azure SQL.",
      hasSpan: false,
    });
    await context.close();
  });

  test("restores a saved chat with language cleanly when chat.js is loaded with defer", async () => {
    let posts = 0;
    const errors = [];
    const { context, page } = await open(browser, (route, request) => {
      if (new URL(request.url()).pathname === "/chat") {
        posts++;
        return json(route, 200, posts === 1
          ? answer("Jordan worked on Azure SQL.", { language: "en" })
          : answer("Oui, chez Contoso.", { language: "fr" }));
      }
      return undefined;
    }, {
      edit: (html) => html.replace('<script src="/assets/chat.js"></script>', '<script src="/assets/chat.js" defer></script>'),
    });
    page.on("pageerror", (error) => errors.push(error.message));

    await ask(page, "Has Jordan used Azure SQL?");
    await page.locator("[data-from=answer]").first().waitFor();

    await page.reload();
    await page.locator("[data-from=answer]").first().waitFor();
    assert.equal(await page.locator("[data-from=answer]").first().textContent(), "Answer:Jordan worked on Azure SQL.");

    await ask(page, "Et chez Contoso ?");
    await page.locator("[data-from=answer]").nth(1).waitFor();
    assert.equal(await page.locator("[data-from=answer]").nth(1).locator(":scope > p").getAttribute("lang"), "fr");
    assert.deepEqual(errors, []);
    await context.close();
  });

  test("falls back to dir=auto when Intl.Locale direction metadata is unavailable", async () => {
    const { context, page } = await open(browser, (route, request) =>
      new URL(request.url()).pathname === "/chat"
        ? json(route, 200, answer("هو، جوردان له Azure SQL سره کار کړی.", { language: "ps" }))
        : undefined, {
      head: "<script>delete Intl.Locale.prototype.getTextInfo; delete Intl.Locale.prototype.textInfo;</script>",
    });

    await ask(page, "آیا جوردان له Azure SQL سره کار کړی؟");
    await page.locator("[data-from=answer]").waitFor();
    const attrs = await page.locator("[data-from=answer]").evaluate((el) => ({
      lang: el.querySelector(":scope > p")?.getAttribute("lang"),
      dir: el.querySelector(":scope > p")?.getAttribute("dir"),
    }));
    assert.deepEqual(attrs, { lang: "ps", dir: "auto" });
    await context.close();
  });
});
