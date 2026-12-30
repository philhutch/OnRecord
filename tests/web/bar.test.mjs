// The shared top bar (header.html): the same on each page, in reach during a long chat, its menu, and undoing New chat.
import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import { gate, json, launch, open, within } from "./harness.mjs";

let browser;
before(async () => { browser = await launch(); });
after(async () => { await browser.close(); });

const long = Array(9).fill("Jordan led a team of four at Fabrikam. ".repeat(6)).join("\n\n");
const answers = (text) => (route, request) =>
  new URL(request.url()).pathname === "/chat" ? json(route, 200, { answer: text, conversationId: "c1", outcome: "Answered" }) : undefined;
const fiveLinks = { profileLinks: '<a href="/about/" data-nav="about">About</a>\n<a href="https://contoso.example">LinkedIn</a>' };
const menuButton = "[popovertarget]";

async function ask(page, text) {
  await page.fill("[data-question]", text);
  await page.click("[data-send]");
}

async function chat(page, turns) {
  for (let turn = 0; turn < turns; turn++) {
    await ask(page, "Question " + turn);
    await page.locator("[data-from=answer]").nth(turn).waitFor();
  }
}

const box = (page, selector) => page.$eval(selector, (element) => {
  const { top, bottom, left, right, width, height } = element.getBoundingClientRect();
  return { top, bottom, left, right, width, height };
});

describe("the same bar on every page", () => {
  for (const width of [1280, 390]) {
    test("the name, links and buttons stay in place between the chat and the resume (" + width + " px)", async () => {
      const { context, page } = await open(browser, () => undefined, { viewport: { width, height: 800 }, values: fiveLinks });
      const layout = async () => {
        if (width < 860) {
          await page.click(menuButton);
        }
        return page.$$eval(".onrecord-bar a, .onrecord-bar button", (items) => items
          .filter((item) => item.getClientRects().length)
          .map((item) => {
            const { top, right } = item.getBoundingClientRect();
            // The current link is bold, so only its own width may differ; compare the edge it starts from.
            return [item.textContent.trim(), Math.round(top), item.closest("nav") ? null : Math.round(right)];
          }));
      };
      const current = () => page.$$eval("[aria-current]", (links) => links.map((link) => link.textContent));

      const onChat = await layout();
      assert.deepEqual(await current(), ["Chat"]);
      await page.click("[data-nav=resume]");
      await page.waitForURL("**/resume/");
      assert.deepEqual(await layout(), onChat);
      assert.deepEqual(await current(), ["Resume"]);
      await context.close();
    });
  }

  test("it holds still while one page fades into another", async () => {
    const { context, page } = await open(browser, answers(long), { reducedMotion: "no-preference" });
    await context.addInitScript(() => {
      window.addEventListener("pagereveal", (event) => {
        window.bar = event.viewTransition && event.viewTransition.ready.then(() => {
          const frames = document.getAnimations()
            .filter((a) => a.effect.pseudoElement === "::view-transition-group(onrecord-bar)")
            .flatMap((a) => a.effect.getKeyframes().map((frame) => frame.transform));
          const to = getComputedStyle(html(), "::view-transition-group(onrecord-bar)").transform;
          return { frames, to };
        });
        function html() { return document.documentElement; }
      });
    });
    await chat(page, 2);
    for (const [link, path] of [["[data-nav=resume]", "/resume/"], ["[data-nav=index]", "/"]]) {
      await page.click(link);
      await page.waitForURL("**" + path);
      await page.waitForFunction(() => window.bar !== undefined);
      const { frames, to } = await page.evaluate(() => window.bar);
      assert.ok(frames.length > 0, "the bar moves on its own on " + path);
      // Both ends of the movement are the top left corner of the window.
      for (const transform of [...frames, to]) {
        assert.match(transform, /^(none|matrix\(1, 0, 0, 1, 0, 0\))$/);
      }
    }
    await context.close();
  });
});

describe("the theme toggle is in the bar from the first paint", () => {
  // The browser can show a page before all of it has arrived, or while its deferred scripts are still on their way.
  for (const [when, attribute] of [["while the page is still arriving", ""], ["while a deferred script is slow", "defer"]]) {
    test(when, async () => {
      const script = gate();
      const resumeBody = `<script src="/slow.js" ${attribute}></script><button data-theme-toggle id="late" hidden>Theme</button>`;
      const { context, page } = await open(browser, async (route, request) => {
        if (new URL(request.url()).pathname !== "/slow.js") {
          return undefined;
        }
        await script.promise;
        await route.fulfill({ contentType: "text/javascript", body: "" });
        return true;
      }, { reducedMotion: "no-preference", values: { resumeBody } });
      await context.addInitScript(() => {
        window.addEventListener("pagereveal", (event) => {
          window.shown = (event.viewTransition ? event.viewTransition.ready : Promise.resolve())
            .then(() => !document.querySelector(".onrecord-header-button[data-theme-toggle]").hidden);
        });
      });
      await page.click("[data-nav=resume]", { noWaitAfter: true });
      await page.waitForURL("**/resume/", { waitUntil: "commit" });
      await page.waitForFunction(() => window.shown);
      assert.equal(await page.evaluate(() => window.shown), true);

      // A toggle further down works too, and each one switches the theme once.
      script.open();
      for (const [toggle, dark] of [["#late", "true"], [".onrecord-header-button[data-theme-toggle]", "false"]]) {
        await page.click(toggle);
        assert.deepEqual(await page.$$eval("[data-theme-toggle]", (all) => all.map((t) => t.getAttribute("aria-pressed"))), [dark, dark, dark]);
      }
      await context.close();
    });
  }

  // Opens a custom chat page with a slow, parser-blocking script after [data-chat], returning after pagereveal has run start().
  async function openSlowChat(edit) {
    const script = gate();
    let hold = false;
    const { context, page } = await open(browser, async (route, request) => {
      if (new URL(request.url()).pathname !== "/slow.js") {
        return undefined;
      }
      if (hold) {
        await script.promise;
      }
      await route.fulfill({ contentType: "text/javascript", body: "" });
      return true;
    }, { colorScheme: "light", reducedMotion: "no-preference", edit });
    await page.click("[data-nav=resume]");
    await page.waitForURL("**/resume/");
    hold = true;
    await context.addInitScript(() => {
      window.addEventListener("pagereveal", (event) => {
        window.revealed = (event.viewTransition ? event.viewTransition.ready : Promise.resolve()).then(() => ({
          toggleShown: document.querySelector(".onrecord-header-button[data-theme-toggle]")?.hidden === false,
          composerShown: !document.querySelector("[data-composer]").hidden,
          latePresent: !!document.querySelector("#late"),
        }));
      });
    });
    await page.click("[data-nav=index]", { noWaitAfter: true });
    await page.waitForURL("**/", { waitUntil: "commit" });
    await page.waitForFunction(() => window.revealed);
    return { context, page, script, revealed: await page.evaluate(() => window.revealed) };
  }

  test("a toggle after a slow script on a custom chat page is shown and kept in sync", async () => {
    const { context, page, script, revealed } = await openSlowChat((html) =>
      html.replace("</body>", '<script src="/slow.js"></script><button data-theme-toggle id="late" hidden>Theme</button></body>'));
    assert.deepEqual(revealed, { toggleShown: true, composerShown: true, latePresent: false });

    // Switching the theme before the slow script finishes still leaves the late toggle in sync once it arrives.
    await page.click(".onrecord-header-button[data-theme-toggle]");
    script.open();
    await page.waitForLoadState("domcontentloaded");
    assert.equal(await page.$eval("#late", (toggle) => toggle.hidden), false);
    assert.deepEqual(await page.$$eval("[data-theme-toggle]", (all) => all.map((t) => t.getAttribute("aria-pressed"))), ["true", "true", "true"]);

    for (const [toggle, dark] of [["#late", "false"], [".onrecord-header-button[data-theme-toggle]", "true"], ["#late", "false"]]) {
      await page.click(toggle);
      assert.deepEqual(await page.$$eval("[data-theme-toggle]", (all) => all.map((t) => t.getAttribute("aria-pressed"))), [dark, dark, dark]);
    }
    await page.emulateMedia({ colorScheme: "dark" });
    await page.waitForFunction(() => [...document.querySelectorAll("[data-theme-toggle]")].every((t) => t.getAttribute("aria-pressed") === "true"));
    await context.close();
  });

  test("a lone toggle after a slow script on a custom chat page is shown and follows system changes", async () => {
    const { context, page, script, revealed } = await openSlowChat((html) => html
      .replaceAll("data-theme-toggle", "data-removed-toggle")
      .replace("</body>", '<script src="/slow.js"></script><button data-theme-toggle id="late" hidden>Theme</button></body>'));
    assert.deepEqual(revealed, { toggleShown: false, composerShown: true, latePresent: false });

    script.open();
    await page.waitForLoadState("domcontentloaded");
    assert.equal(await page.$eval("#late", (toggle) => toggle.hidden), false);
    assert.equal(await page.getAttribute("#late", "aria-pressed"), "false");

    await page.click("#late");
    assert.equal(await page.getAttribute("html", "data-theme"), "dark");
    assert.equal(await page.getAttribute("#late", "aria-pressed"), "true");

    await page.click("#late");
    assert.equal(await page.getAttribute("html", "data-theme"), null);
    assert.equal(await page.getAttribute("#late", "aria-pressed"), "false");

    await page.emulateMedia({ colorScheme: "dark" });
    await page.waitForFunction(() => document.querySelector("#late").getAttribute("aria-pressed") === "true");
    await context.close();
  });
});

test("only the current page has a line when colours are forced", async () => {
  const { context, page } = await open(browser, () => undefined, { forcedColors: "active" });
  const line = (nav, side = "borderBlockEndColor") => page.$eval(`[data-nav=${nav}]`, (link, side) => getComputedStyle(link)[side], side);
  const background = await page.$eval(".onrecord-bar", (bar) => getComputedStyle(bar).backgroundColor);
  assert.equal(await line("resume"), background);
  assert.notEqual(await line("index"), background);
  assert.equal(await line("index", "borderBlockStartColor"), background);
  await context.close();
});

describe("in reach during a long chat", () => {
  for (const [name, viewport] of [["desktop", { width: 1280, height: 800 }], ["phone", { width: 390, height: 844 }]]) {
    test("New chat and the links are in view anywhere in the chat (" + name + ")", async () => {
      const { context, page } = await open(browser, answers(long), { viewport });
      await chat(page, 3);
      const height = await page.evaluate(() => document.documentElement.scrollHeight);
      assert.ok(height > 2 * viewport.height);
      for (const y of [0, height / 2, height]) {
        await page.evaluate((top) => window.scrollTo({ top, behavior: "instant" }), y);
        assert.equal((await box(page, ".onrecord-bar")).top, 0);
        // On top of the chat, not only at that place.
        for (const selector of ["[data-new-chat]", viewport.width < 860 ? menuButton : "[data-nav=resume]"]) {
          assert.ok(await page.$eval(selector, (item) => {
            const { left, top, width, height } = item.getBoundingClientRect();
            return item.contains(document.elementFromPoint(left + width / 2, top + height / 2));
          }), selector + " at " + y);
        }
      }
      await context.close();
    });
  }

  test("links into the resume and the focused element are clear of the bar", async () => {
    const body = Array(12).fill('<p style="height: 200px">Built web apps.</p><p><a href="#fabrikam">Fabrikam</a></p>').join("");
    const { context, page } = await open(browser, () => undefined, {
      values: { resumeBody: body + '<section id="fabrikam"><h2>Fabrikam</h2></section>' + body },
    });
    await page.goto(page.url() + "resume/#fabrikam");
    const bar = await box(page, ".onrecord-bar");
    await page.waitForFunction(() => window.scrollY > 0);
    assert.ok((await box(page, "#fabrikam")).top >= bar.bottom);
    for (let i = 0; i < 8; i++) {
      await page.keyboard.press("Shift+Tab");
      const top = await page.evaluate(() => document.activeElement.getBoundingClientRect().top);
      assert.ok(top >= bar.bottom, "focus " + i + " at " + top);
    }
    await context.close();
  });
});

describe("room for the name", () => {
  for (const width of [360, 390, 601, 768, 859, 860]) {
    test("one row with New chat and five links at " + width + " px", async () => {
      const { context, page } = await open(browser, answers("Yes."), {
        viewport: { width, height: 700 }, values: { ...fiveLinks, name: "Jordan Lee-Sampleson" },
      });
      await chat(page, 1);
      const name = await page.$eval(".onrecord-bar-name", (link) => ({ shown: link.clientWidth, needed: link.scrollWidth }));
      // Fonts differ between machines, so this checks the room, which is enough for most names, not that this one fits.
      assert.ok(name.shown >= Math.min(name.needed, 160), JSON.stringify(name));
      if (width >= 860) {
        const links = await page.$eval("[data-site-menu]", (nav) => ({ shown: nav.clientWidth, needed: nav.scrollWidth }));
        assert.ok(links.shown >= links.needed, JSON.stringify(links));
      }
      assert.equal((await box(page, ".onrecord-bar")).height, 57);
      const sizes = await page.$$eval(".onrecord-bar button", (buttons) => buttons.map((b) => b.getBoundingClientRect()).filter((r) => r.width)
        .map((r) => Math.min(r.width, r.height)));
      assert.ok(Math.min(...sizes) >= 44, String(sizes));
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), width);
      await context.close();
    });
  }

  test("a name that is too long is cut short", async () => {
    const { context, page } = await open(browser, answers("Yes."), { viewport: { width: 360, height: 700 }, values: { name: "Jordan ".repeat(9) } });
    await chat(page, 1);
    assert.equal((await box(page, ".onrecord-bar")).height, 57);
    assert.ok((await box(page, menuButton)).right <= 360);
    await context.close();
  });
});

describe("the menu", () => {
  test("works by touch and keyboard without JavaScript, on a phone on its side", async () => {
    const { context, page } = await open(browser, () => undefined, {
      viewport: { width: 568, height: 320 }, hasTouch: true, javaScriptEnabled: false, values: { profileLinks: fiveLinks.profileLinks.repeat(2) },
    });
    const last = page.locator("[data-site-menu] a").last();
    assert.equal(await last.isVisible(), false);
    await page.tap(menuButton);
    const menu = await page.locator("[data-site-menu]").boundingBox();
    assert.ok(menu.y + menu.height <= 320);
    await last.scrollIntoViewIfNeeded();
    const item = await last.boundingBox();
    assert.ok(item.height >= 44 && item.y + item.height <= 320);
    await page.keyboard.press("Escape");
    assert.equal(await last.isVisible(), false);

    await page.focus(menuButton);
    await page.keyboard.press("Enter");
    for (let i = 0; i < 7; i++) {
      await page.keyboard.press("Tab");
    }
    assert.equal(await page.locator(":focus").textContent(), "Contact");
    await context.close();
  });

  test("closes after following a link, and when the window grows to show the links as a row", async () => {
    const { context, page } = await open(browser, () => undefined, { viewport: { width: 390, height: 700 } });
    const isOpen = () => page.$eval("[data-site-menu]", (menu) => menu.matches(":popover-open"));
    await page.click(menuButton);
    assert.equal(await isOpen(), true);
    await page.$eval("[data-contact]", (link) => { link.href = "#"; link.click(); });
    assert.equal(await isOpen(), false);
    await page.click(menuButton);
    await page.setViewportSize({ width: 900, height: 700 });
    await page.waitForFunction(() => !document.querySelector("[data-site-menu]").matches(":popover-open"));
    assert.ok(await page.isVisible("[data-nav=resume]"));
    await context.close();
  });

  test("shows that the dark theme is on without relying on colour", async () => {
    const { context, page } = await open(browser, () => undefined, { viewport: { width: 390, height: 700 }, colorScheme: "light" });
    await page.click(menuButton);
    const mark = () => page.$eval(".onrecord-bar-theme", (toggle) => getComputedStyle(toggle, "::after").content);
    assert.equal(await mark(), "none");
    await page.click(".onrecord-bar-theme");
    assert.match(await mark(), /✓/);
    await context.close();
  });

  test("opens at the end of the bar right to left too", async () => {
    const { context, page } = await open(browser, () => undefined, { viewport: { width: 390, height: 700 } });
    await page.evaluate(() => document.documentElement.setAttribute("dir", "rtl"));
    await page.click(menuButton);
    assert.equal((await box(page, "[data-site-menu]")).left, 12);
    await context.close();
  });
});

describe("undoing New chat", () => {
  // Answers wait until released; sent holds the questions' request bodies.
  async function held(options) {
    const sent = [];
    const gates = [];
    const arrivals = [];
    const arrival = (index) => (arrivals[index] ??= gate());
    const opened = await open(browser, async (route, request) => {
      if (new URL(request.url()).pathname !== "/chat") {
        return undefined;
      }
      const wait = gate();
      gates.push(wait);
      sent.push(request.postDataJSON());
      arrival(gates.length - 1).open();
      const text = await wait.promise;
      // The page has cancelled a cleared chat's request, so there may be nothing left to answer.
      return json(route, 200, { answer: text, conversationId: "c1", outcome: "Answered" }).catch(() => true);
    }, options);
    const asked = (index) => within(arrival(index).promise, 5000, "question " + (index + 1) + " sent to the API");
    const release = async (index, text) => {
      await asked(index);
      gates[index].open(text);
    };
    return { ...opened, sent, asked, release };
  }
  const saved = (page) => page.evaluate(() => JSON.parse(localStorage.getItem("onrecord-chat")));
  const texts = (page) => page.$$eval("[data-thread] [data-from]", (messages) => messages.map((message) => message.querySelector("p").textContent));

  test("brings back the complete turns, not a question still waiting or its late answer", async () => {
    const { context, page, sent, asked, release } = await held();
    await ask(page, "First?");
    await release(0, "One.");
    await page.locator("[data-from=answer]").waitFor();
    const before = await saved(page);
    await ask(page, "Second?");
    await page.locator("[data-pending]").waitFor();
    await asked(1);

    await page.click("[data-new-chat]");
    assert.equal(await page.textContent("[data-status]"), "Chat cleared. Undo");
    assert.equal(await saved(page), null);
    assert.equal(await page.getAttribute("[data-chat]", "data-state"), "landing");

    await page.click("[data-undo]");
    assert.deepEqual(await texts(page), ["First?", "One."]);
    assert.equal(await page.inputValue("[data-question]"), "Second?");
    assert.equal(await page.textContent("[data-status]"), "Chat restored.");
    // The same date as before, so undoing doesn't keep the chat for longer.
    assert.deepEqual(await saved(page), before);

    await release(1, "Too late.");
    await page.waitForTimeout(200);
    assert.deepEqual(await texts(page), ["First?", "One."]);

    await page.click("[data-send]");
    await release(2, "Two.");
    await page.locator("[data-from=answer]").nth(1).waitFor();
    assert.deepEqual(await texts(page), ["First?", "One.", "Second?", "Two."]);
    assert.equal(sent[2].conversationId, "c1");
    await context.close();
  });

  test("with only an unanswered question, it goes back in the box", async () => {
    const { context, page } = await held();
    await ask(page, "First?");
    await page.click("[data-new-chat]");
    await page.click("[data-undo]");
    assert.equal(await page.getAttribute("[data-chat]", "data-state"), "landing");
    assert.equal(await page.inputValue("[data-question]"), "First?");
    assert.equal(await saved(page), null);
    await context.close();
  });

  test("keeps what the visitor typed since, and is gone once a new question is sent", async () => {
    const { context, page, sent, release } = await held();
    await ask(page, "First?");
    await release(0, "One.");
    await page.locator("[data-from=answer]").waitFor();
    await page.fill("[data-question]", "Draft");
    await page.click("[data-new-chat]");
    await page.fill("[data-question]", "Newer");
    await page.click("[data-undo]");
    assert.equal(await page.inputValue("[data-question]"), "Newer");

    await page.click("[data-new-chat]");
    await ask(page, "Fresh?");
    assert.equal(await page.locator("[data-undo]").count(), 0);
    await release(1, "Two.");
    await page.locator("[data-from=answer]").waitFor();
    assert.deepEqual(await texts(page), ["Fresh?", "Two."]);
    assert.equal(sent[1].conversationId, null);
    await context.close();
  });

  for (const [outcome, settle] of [["finishes", "resolve"], ["fails", "reject"]]) {
    test("is still offered when copying the chat " + outcome + " late", async () => {
      const { context, page, release } = await held();
      await ask(page, "First?");
      await release(0, "One.");
      await page.locator("[data-from=answer]").waitFor();
      await page.evaluate(() => {
        navigator.clipboard.writeText = () => new Promise((resolve, reject) => { window.copying = { resolve, reject }; });
      });
      await page.click("[data-copy-chat]");
      await page.click("[data-new-chat]");
      await page.evaluate((settle) => window.copying[settle](), settle);
      await page.waitForTimeout(100);
      assert.equal(await page.textContent("[data-status]"), "Chat cleared. Undo");
      await page.click("[data-undo]");
      assert.deepEqual(await texts(page), ["First?", "One."]);
      await context.close();
    });
  }

  test("on touch screens neither New chat nor Undo opens the keyboard", async () => {
    const { context, page, release } = await held({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    await ask(page, "First?");
    await release(0, "One.");
    await page.locator("[data-from=answer]").waitFor();
    await page.tap("[data-new-chat]");
    assert.equal(await page.evaluate(() => document.activeElement.hasAttribute("data-undo")), true);
    await page.tap("[data-undo]");
    assert.equal(await page.evaluate(() => document.activeElement.hasAttribute("data-thread")), true);
    await context.close();
  });
});
