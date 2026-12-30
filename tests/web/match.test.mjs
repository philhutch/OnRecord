// Matching a job posting: the paste box, what is on record for each line, and how both fit in with the chat. The API is a fake one that
// answers in the shape of POST /match.
import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import { gate, json, launch, open, within } from "./harness.mjs";

let browser;
before(async () => { browser = await launch(); });
after(async () => { await browser?.close(); });

const SHORT = "Senior Backend Developer\n\nWhat you'll bring\n- C# and .NET\n- Kafka\n\nWhat we offer\n- Four weeks of vacation";
const LONG = SHORT + "\n\nAbout Northwind\n" + "Northwind helps food importers run their orders. ".repeat(25).trim();

const projects = {
  migration: { kind: "project", title: "Order platform migration", anchor: "project-order-platform-migration" },
  signIn: { kind: "project", title: "Multi-tenant sign-in", anchor: "project-tenant-authorization" },
  reporting: { kind: "project", title: "Reporting API", anchor: "project-reporting-api" },
  billing: { kind: "project", title: "Billing service", anchor: "project-billing" },
  search: { kind: "project", title: "Product search", anchor: "project-search" },
};
const by = (project, ...skills) => ({ ...projects[project], skills });

// A requirement as the API returns it. words maps the words in the line to [skill, note?, status?].
function line(text, words = {}, sources = [], niceToHave = false) {
  const matches = Object.entries(words).map(([word, [skill, note = null, status = "Evidenced"]]) =>
    ({ start: text.indexOf(word), length: word.length, skill, status, note }));
  return { text, niceToHave, matches, sources };
}
const LISTED = "ListedWithoutEvidence";
const matched = (requirements, skipped = []) => ({ conversationId: "c1", outcome: "Matched", answer: null, requirements, skipped });
const without = (outcome, answer) => ({ conversationId: "c1", outcome, answer, requirements: [], skipped: [] });
const simple = matched([line("C# and .NET", { "C#": ["C#"], ".NET": [".NET"] }, [by("migration", "C#", ".NET")]), line("Kafka")], ["Four weeks of vacation"]);

// Opens the page with an API that gives replies in turn (the last one again and again), and keeps the requests it gets. A reply is a
// body for a 200, a [status, body], or a function of the route. Motion is off unless a test asks for it, because clicks wait for it.
async function start(replies, options) {
  const sent = [];
  const opened = await open(browser, (route, request) => {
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

async function match(page, posting = SHORT) {
  await page.locator("[data-action=job-match]:visible").last().click();
  await page.fill("[data-posting]", posting);
  await page.click("[data-match-posting]");
}

const result = (page) => page.locator("[data-outcome=Matched]");
const words = (locator) => locator.evaluateAll((all) => all.map((element) => element.textContent.replace(/\s+/g, " ").trim()));
const focused = (page, selector) => page.evaluate((selector) => document.activeElement.matches(selector), selector);
const status = (page) => page.textContent("[data-status]");

describe("the paste box", () => {
  test("takes the ask box's place, and gives it back with nothing lost", async () => {
    const { context, page } = await start([simple], { reducedMotion: "no-preference" });
    await page.fill("[data-question]", "A question I haven't sent");
    await page.click("[data-starters] [data-action=job-match]");

    const shown = () => page.evaluate(() => ["[data-ask-form]", "[data-starters]", "[data-job-form]", "[data-when=chat].onrecord-notice", "[data-when=job].onrecord-notice"]
      .map((selector) => document.querySelector(selector).getClientRects().length > 0));
    assert.deepEqual(await shown(), [false, false, true, false, true]);
    assert.equal(await focused(page, "[data-posting]"), true);
    assert.equal(await page.textContent("[data-posting-counter]"), "0 of 8,000 characters");
    await page.fill("[data-posting]", SHORT);
    assert.equal(await page.textContent("[data-posting-counter]"), SHORT.length + " of 8,000 characters");

    await page.click("[data-action=chat]");
    assert.deepEqual(await shown(), [true, true, false, true, false]);
    assert.equal(await page.inputValue("[data-question]"), "A question I haven't sent");
    assert.equal(await focused(page, "[data-starters] [data-action=job-match]"), true);

    await page.keyboard.press("Enter");
    assert.equal(await page.inputValue("[data-posting]"), SHORT);
    await context.close();
  });

  test("gives a long chat back at the same place", async () => {
    const { context, page } = await start([matched(Array.from({ length: 30 }, (_, index) => line("Requirement " + index)))]);
    await match(page);
    await result(page).waitFor();
    await page.evaluate(() => window.scrollTo(0, 700));
    await page.evaluate(() => document.querySelector(".onrecord-match [data-action=job-match]").click());
    assert.notEqual(await page.evaluate(() => window.scrollY), 700);
    await page.click("[data-action=chat]");
    assert.equal(await page.evaluate(() => window.scrollY), 700);
    await context.close();
  });

  test("works by keyboard", async () => {
    const { context, page, sent } = await start([simple]);
    await page.focus("[data-starters] [data-action=job-match]");
    await page.keyboard.press("Enter");
    await page.keyboard.type("C# and .NET");
    await page.keyboard.press("Enter");
    await page.keyboard.type("Kafka");
    await page.keyboard.press("Tab");
    assert.equal(await focused(page, "[data-action=chat]"), true);
    await page.keyboard.press("Tab");
    assert.equal(await focused(page, "[data-match-posting]"), true);
    await page.keyboard.press("Space");
    await result(page).waitFor();
    assert.equal(sent[0].posting, "C# and .NET\nKafka");
    assert.equal(await focused(page, "[data-question]"), true);
    await context.close();
  });

  test("has its label and its help for screen readers", async () => {
    const { context, page } = await start([simple]);
    await page.click("[data-action=job-match]:visible");
    const box = page.getByRole("textbox", { name: "Paste the job posting" });
    await box.fill("Kafka");
    assert.equal(await box.evaluate((element) => element.getAttribute("aria-describedby").split(" ")
      .map((id) => document.getElementById(id).textContent).join(" ")),
    "The whole thing is fine. You'll see what Jordan Lee has on record for each requirement. 5 of 8,000 characters");
    await context.close();
  });

  // The ways text gets into the ask box without being typed.
  const WAYS = [
    ["pasted", async (page, text) => {
      await page.evaluate((text) => navigator.clipboard.writeText(text), text);
      await page.keyboard.press("ControlOrMeta+V");
    }],
    ["pasted, with only a paste event,", (page, text) => page.evaluate((text) => {
      const data = new DataTransfer();
      data.setData("text/plain", text);
      document.querySelector("[data-question]").dispatchEvent(new ClipboardEvent("paste", { clipboardData: data, cancelable: true, bubbles: true }));
    }, text)],
    ["put in by a phone's keyboard", (page, text) => page.keyboard.insertText(text)],
    ["dropped", (page, text) => page.evaluate((text) => {
      const data = new DataTransfer();
      data.setData("text/plain", text);
      document.querySelector("[data-question]").dispatchEvent(new InputEvent("beforeinput", { inputType: "insertFromDrop", dataTransfer: data, cancelable: true, bubbles: true }));
    }, text)],
  ];
  for (const [name, put] of WAYS) {
    test("gets a whole posting that is " + name + " into the ask box, uncut, and says why", async () => {
      const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
      await page.fill("[data-question]", "Does Jordan fit this? ");
      await put(page, LONG);

      assert.ok(LONG.length > 1000);
      assert.equal(await page.inputValue("[data-posting]"), LONG);
      assert.equal(await status(page), "That was too long for a chat question, so it's ready to match as a job posting.");
      assert.equal(await focused(page, "[data-posting]"), true);
      assert.equal(await page.$eval("[data-posting]", (box) => box.scrollTop), 0);
      await page.click("[data-action=chat]");
      assert.equal(await page.inputValue("[data-question]"), "Does Jordan fit this? ");
      assert.equal(await focused(page, "[data-question]"), true);
      assert.equal(await status(page), "");
      await context.close();
    });
  }

  // The box can hold 1,000 characters. What is in it counts too, and a selection makes room.
  const PART = "What you'll bring\n- C#\n" + "- Orders that arrive on time\n".repeat(30).trim();
  for (const [name, put] of WAYS) {
    test("gets a posting that is " + name + " into the ask box when what is there leaves no room for it", async () => {
      const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
      const typed = "x".repeat(1000 - PART.length + 1);
      await page.fill("[data-question]", typed);
      await put(page, PART);

      assert.ok(PART.length > 200 && PART.length < 1000);
      assert.equal(await page.inputValue("[data-posting]"), PART);
      assert.equal(await status(page), "That was too long for a chat question, so it's ready to match as a job posting.");
      await page.click("[data-action=chat]");
      assert.equal(await page.inputValue("[data-question]"), typed);
      await context.close();
    });
  }

  for (const [name, put] of WAYS) {
    test("keeps a few words that are " + name + " out of a full ask box, and says why", async () => {
      const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
      await page.fill("[data-question]", "x".repeat(995));
      await put(page, "\nKafka, C# and .NET\n");
      assert.equal(await page.inputValue("[data-question]"), "x".repeat(995));
      assert.equal(await status(page), "Please keep your question under 1000 characters.");
      assert.equal(await page.isHidden("[data-job-form]"), true);

      await page.keyboard.press("Backspace");
      assert.equal(await status(page), "");
      await context.close();
    });
  }

  for (const [name, part] of [["short list", "C#\nKafka"], ["long paragraph", "You will build the services behind our order platform. ".repeat(4).trim()]]) {
    test("takes a " + name + " that the ask box has no room for", async () => {
      const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
      await page.fill("[data-question]", "x".repeat(995));
      await WAYS[0][1](page, part);
      assert.equal(await page.inputValue("[data-posting]"), part);
      assert.equal(await page.inputValue("[data-question]"), "x".repeat(995));
      await context.close();
    });
  }

  test("lets a paste take the place of what is selected in the ask box", async () => {
    const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
    await page.fill("[data-question]", "x".repeat(990));
    await page.press("[data-question]", "ControlOrMeta+A");
    await page.evaluate((text) => navigator.clipboard.writeText(text), PART + "\n".repeat(400));
    await page.keyboard.press("ControlOrMeta+V");
    assert.equal((await page.inputValue("[data-question]")).trim(), PART);
    assert.equal(await page.isHidden("[data-job-form]"), true);
    await context.close();
  });

  test("counts what is selected when a text is dropped beside it", async () => {
    const { context, page } = await start([simple]);
    await page.fill("[data-question]", "x".repeat(990));
    await page.press("[data-question]", "ControlOrMeta+A");
    await WAYS.find(([name]) => name === "dropped")[1](page, PART);
    assert.equal(await page.inputValue("[data-posting]"), PART);
    await context.close();
  });

  test("lets words be moved within a full ask box", async () => {
    const { context, page } = await start([simple]);
    await page.fill("[data-question]", "Kafka " + "word ".repeat(198).trim());
    const box = await page.locator("[data-question]").boundingBox();
    await page.$eval("[data-question]", (question) => { question.scrollTop = 0; question.setSelectionRange(0, 0); });
    await page.mouse.dblclick(box.x + 30, box.y + 26);
    assert.equal(await page.evaluate(() => String(window.getSelection()).trim()), "Kafka");
    await page.mouse.move(box.x + 30, box.y + 26);
    await page.mouse.down();
    await page.mouse.move(box.x + 200, box.y + 30, { steps: 5 });
    await page.mouse.up();
    const value = await page.inputValue("[data-question]");
    assert.match(value, /^\s?word .*Kafka/);
    assert.equal(value.match(/word/g).length, 198);
    assert.equal(await status(page), "");
    assert.equal(await page.isHidden("[data-job-form]"), true);
    await context.close();
  });

  test("leaves typing in a full ask box to the browser's own limit", async () => {
    const { context, page } = await start([simple]);
    await page.fill("[data-question]", "x".repeat(998));
    await page.keyboard.type("yyyy");
    // While a phone's keyboard puts a text together, or corrects a word, each event has all of it, although most of it is in the box already.
    const stopped = await page.$eval("[data-question]", (question) => [
      { inputType: "insertCompositionText", data: "word ".repeat(50), isComposing: true }, { inputType: "insertReplacementText", data: "words" }]
      .map((init) => !question.dispatchEvent(new InputEvent("beforeinput", { ...init, cancelable: true, bubbles: true }))));
    assert.deepEqual(stopped, [false, false]);
    assert.equal(await page.inputValue("[data-question]"), "x".repeat(998) + "yy");
    assert.equal(await page.textContent("[data-counter]"), "1000 of 1000 characters");
    assert.equal(await status(page), "");
    assert.equal(await page.isHidden("[data-job-form]"), true);
    await context.close();
  });

  test("keeps the posting that was in it when a long text is pasted into the ask box", async () => {
    const { context, page } = await start([simple]);
    await page.click("[data-action=job-match]:visible");
    await page.fill("[data-posting]", "Kafka, edited");
    await page.click("[data-action=chat]");
    await page.focus("[data-question]");
    await page.keyboard.insertText(LONG);
    assert.equal(await page.inputValue("[data-posting]"), LONG);
    assert.equal(await status(page), "That was too long for a chat question, so it's ready to match as a job posting. Your other posting is kept too. Swap them");
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-posting]"), "Kafka, edited");
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-posting]"), LONG);

    // The offer is there again each time the box opens, and when the box is emptied by hand the other one takes its place.
    await page.click("[data-action=chat]");
    assert.equal(await status(page), "");
    await page.click("[data-draft]");
    assert.equal(await status(page), "Your other posting is kept too. Swap them");
    await page.fill("[data-posting]", "");
    await page.click("[data-action=chat]");
    await page.click("[data-draft]");
    assert.equal(await page.inputValue("[data-posting]"), "Kafka, edited");
    assert.equal(await status(page), "");
    await context.close();
  });

  test("keeps the other posting too when the new one is over the limit", async () => {
    const { context, page } = await start([simple]);
    const tooLong = "That's over 8,000 characters. Try pasting just the list of what they're looking for.";
    await page.click("[data-action=job-match]:visible");
    await page.fill("[data-posting]", "Kafka");
    await page.click("[data-action=chat]");
    await page.focus("[data-question]");
    await page.keyboard.insertText("Kafka and more ".repeat(550).trim());
    assert.equal(await status(page), tooLong + " Your other posting is kept too. Swap them");
    await page.fill("[data-posting]", "Oracle");
    assert.equal(await status(page), "Your other posting is kept too. Swap them");
    await context.close();
  });

  test("can be reached again from the ask box, as long as a posting is in it", async () => {
    const { context, page } = await start([{ answer: "Yes.", conversationId: "c1", outcome: "Answered" }, simple]);
    assert.equal(await page.isHidden("[data-draft]"), true);
    await page.click("[data-action=job-match]:visible");
    await page.click("[data-action=chat]");
    assert.equal(await page.isHidden("[data-draft]"), true);
    await page.click("[data-action=job-match]:visible");
    await page.fill("[data-posting]", SHORT);
    await page.click("[data-action=chat]");

    // An ordinary answer has no other button that leads there.
    await page.fill("[data-question]", "Does Jordan know Kafka?");
    await page.press("[data-question]", "Enter");
    await page.locator("[data-outcome=Answered]").waitFor();
    await page.getByRole("button", { name: "Back to your posting" }).click();
    assert.equal(await page.inputValue("[data-posting]"), SHORT);
    assert.equal(await focused(page, "[data-posting]"), true);
    await page.click("[data-action=chat]");
    assert.equal(await focused(page, "[data-draft]"), true);
    await page.click("[data-draft]");
    await page.click("[data-match-posting]");
    await result(page).waitFor();
    assert.equal(await page.isHidden("[data-draft]"), true);
    await context.close();
  });

  test("leaves a shorter paste in the ask box", async () => {
    const { context, page } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
    await page.focus("[data-question]");
    await page.evaluate((text) => navigator.clipboard.writeText(text), "Experience with C# and .NET");
    await page.keyboard.press("ControlOrMeta+V");
    assert.equal(await page.inputValue("[data-question]"), "Experience with C# and .NET");
    assert.equal(await page.isHidden("[data-job-form]"), true);
    await context.close();
  });

  test("cuts nothing over the limit: it says by how much, and the button waits", async () => {
    const { context, page, sent } = await start([simple], { permissions: ["clipboard-read", "clipboard-write"] });
    const long = "Kafka and more ".repeat(550).trim();
    await page.focus("[data-question]");
    await page.evaluate((text) => navigator.clipboard.writeText(text), long);
    await page.keyboard.press("ControlOrMeta+V");
    assert.equal(await page.inputValue("[data-posting]"), long);
    assert.equal(await page.textContent("[data-posting-counter]"), "8,249 of 8,000 characters, 249 too many");
    assert.equal(await status(page), "That's over 8,000 characters. Try pasting just the list of what they're looking for.");
    assert.equal(await page.isDisabled("[data-match-posting]"), true);
    await page.$eval("[data-job-form]", (form) => form.requestSubmit());
    assert.equal(sent.length, 0);

    // Nor is what is pasted into the box itself.
    await page.fill("[data-posting]", "");
    await page.keyboard.press("ControlOrMeta+V");
    assert.equal(await page.inputValue("[data-posting]"), long);

    // It says so again when the box is opened again, and stops once the text fits.
    await page.click("[data-action=chat]");
    assert.equal(await status(page), "");
    await page.click("[data-action=job-match]:visible");
    assert.match(await status(page), /^That's over 8,000 characters/);
    await page.fill("[data-posting]", "Kafka");
    assert.equal(await status(page), "");
    assert.equal(await page.textContent("[data-posting-counter]"), "5 of 8,000 characters");
    assert.equal(await page.isDisabled("[data-match-posting]"), false);
    await context.close();
  });

  test("doesn't send an empty box", async () => {
    const { context, page, sent } = await start([simple]);
    await page.click("[data-action=job-match]:visible");
    await page.fill("[data-posting]", " \n ");
    await page.click("[data-match-posting]");
    assert.equal(await focused(page, "[data-posting]"), true);
    assert.equal(sent.length, 0);
    await context.close();
  });
});

describe("what is on record for a posting", () => {
  const varied = matched([
    line("Kafka or another message broker"),
    line("Domain-driven design", { "Domain-driven design": ["Domain-driven design"] }, [by("migration", "Domain-driven design")], true),
    line("C# services running on Kubernetes", { "C#": ["C#", "Main language."], Kubernetes: ["Kubernetes", "Used occasionally.", LISTED] },
      [by("reporting", "C#"), by("migration", "C#")]),
    line("Kubernetes operators", { Kubernetes: ["Kubernetes", "Used occasionally.", LISTED] }),
    line("Azure SQL or SQL Server", { "Azure SQL": ["Azure SQL"], "SQL Server": ["SQL Server"] }, [by("migration", "Azure SQL"), by("reporting", "SQL Server")]),
    line("Helm", { Helm: ["Helm", null, LISTED] }),
  ], ["Four weeks of vacation", "Apply by <b>Friday</b>"]);

  test("puts each line in its group, what is required first, with the matching words marked", async () => {
    const { context, page } = await start([varied]);
    await match(page);
    await result(page).waitFor();

    const groups = await page.$$eval("[data-match-group]", (all) => all.map((group) => [
      group.querySelector("h3").textContent,
      ...[...group.querySelectorAll("[data-match-line]")].map((line) => line.textContent.replace(/\s+/g, " ").trim()),
    ]));
    assert.deepEqual(groups, [
      ["Found on record", "C# services running on Kubernetes", "Azure SQL or SQL Server", "Domain-driven design (nice to have)"],
      ["Listed, with no project to show it", "Kubernetes operators", "Helm"],
      ["Worth asking about", "Kafka or another message broker"],
    ]);
    assert.deepEqual(await words(page.locator("mark")), ["C#", "Kubernetes", "Azure SQL", "SQL Server", "Domain-driven design", "Kubernetes", "Helm"]);
    assert.deepEqual(await words(page.locator("[data-match-words]")), ["Matched: C# and Kubernetes.", "Matched: Azure SQL and SQL Server.",
      "Matched: Domain-driven design.", "Matched: Kubernetes.", "Matched: Helm."]);
    await context.close();
  });

  test("says which skill a project shows, and which has none", async () => {
    const { context, page } = await start([varied]);
    await match(page);
    const row = (index) => page.locator("[data-match-rows] > li").nth(index);
    await result(page).waitFor();

    // The projects are for C#. The note says so for the other one, so they need no label.
    assert.deepEqual(await words(row(0).locator("[data-match-project]")), ["Reporting API", "Order platform migration"]);
    assert.deepEqual(await words(row(0).locator(".onrecord-match-note")), ["C#: Main language.", "Kubernetes: listed, with no project to show it. Used occasionally."]);
    assert.deepEqual(await words(row(1).locator("[data-match-project]")), ["Order platform migration (Azure SQL)", "Reporting API (SQL Server)"]);
    // Under the heading that says there is no project, only the note is left to say.
    assert.deepEqual(await words(row(3).locator(".onrecord-match-note")), ["Kubernetes: Used occasionally."]);
    assert.equal(await row(4).locator(".onrecord-match-note").count(), 0);
    assert.equal(await row(3).locator("[data-match-shown]").count(), 0);
    assert.deepEqual(await row(1).locator("[data-match-project] a").evaluateAll((links) => links.map((link) => link.getAttribute("href"))),
      ["https://jordan.example/resume/#project-order-platform-migration", "https://jordan.example/resume/#project-reporting-api"]);
    await context.close();
  });

  test("says nothing about the skills of a project that comes without any", async () => {
    const { context, page } = await start([matched([line("C# and .NET", { "C#": ["C#"], ".NET": [".NET"] }, [by("migration", "C#", ".NET"), by("signIn")])])]);
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await words(page.locator("[data-match-project]")), ["Order platform migration", "Multi-tenant sign-in"]);
    await context.close();
  });

  test("shows three projects and the rest on request, or more when a skill needs one", async () => {
    const all = (...skills) => ["migration", "signIn", "reporting", "billing", "search"].map((project) => by(project, ...skills));
    const cSharp = { "C#": ["C#"] };
    const four = { "C#": ["C#"], ".NET": [".NET"], Redis: ["Redis"], Kafka: ["Kafka"] };
    const { context, page } = await start([matched([
      line("C#", cSharp, all("C#")),
      line("C# again", cSharp, all("C#").slice(0, 4)),
      line("C#, .NET, Redis and Kafka", four, [by("migration", "C#"), by("signIn", ".NET"), by("reporting", "Redis"), by("billing", "Kafka"), by("search", "C#"), by("search", "C#")]),
    ])]);
    await match(page);
    await result(page).waitFor();
    const visible = (index) => page.locator("[data-match-rows] > li").nth(index).locator("[data-match-project]:visible").count();
    // Four are all shown, because "1 more" takes as much room as the project itself.
    assert.deepEqual([await visible(0), await visible(1), await visible(2)], [3, 4, 4]);

    const more = page.getByRole("button", { name: "2 more for: C#", exact: true });
    await more.click();
    assert.equal(await visible(0), 5);
    assert.equal(await more.count(), 0);
    // The focus goes to the first of the projects that were folded.
    assert.equal(await page.evaluate(() => document.activeElement.textContent), "Billing service");
    await context.close();
  });

  test("marks two matches that share a word once", async () => {
    const { context, page } = await start([matched([line("Microsoft Azure SQL and T-SQL",
      { "Microsoft Azure": ["Azure"], "Azure SQL": ["Azure SQL"], "T-SQL": ["T-SQL"] }, [by("migration", "Azure", "Azure SQL", "T-SQL")])])]);
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await words(page.locator("mark")), ["Microsoft Azure SQL", "T-SQL"]);
    assert.deepEqual(await words(page.locator("[data-match-line]")), ["Microsoft Azure SQL and T-SQL"]);
    await context.close();
  });

  test("marks nothing for a match that isn't in the line", async () => {
    const at = (start, length) => ({ start, length, skill: "C#", status: "Evidenced", note: null });
    const { context, page } = await start([matched([{ ...line("Kafka"), matches: [at(-1, 3), at(3, 9), at(0, 0), at("0", 5), null] }, line("C#", { "C#": ["C#"] })])]);
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await words(page.locator("mark")), ["C#"]);
    assert.deepEqual(await words(page.locator("[data-match-group=open] [data-match-line]")), ["Kafka"]);
    await context.close();
  });

  test("never says that a requirement is met or missing, and gives no score", async () => {
    const { context, page } = await start([varied]);
    await match(page);
    await result(page).waitFor();
    const text = await page.evaluate(() => {
      const copy = document.querySelector(".onrecord-match").cloneNode(true);
      copy.querySelectorAll("[data-match-line], [data-match-skipped] li, .onrecord-visually-hidden").forEach((element) => element.remove());
      return copy.textContent;
    });
    assert.doesNotMatch(text, /\bmeets?\b|\bmet\b|\bmissing\b|not on record|doesn't|\d+ (of|out of|\/) \d+|%/i);
    await context.close();
  });

  test("shows a posting's own text as text, also when it looks like markup or like a template", async () => {
    const image = "<img src=x onerror=\"window.broken = true\">";
    const odd = image + " {line} {skills} {count} C# " + image;
    const { context, page } = await start([matched([line(odd, { "C#": ["C#", "A {skill} note"] }, [by("migration", "C#")]), line("{words} {line}")], ["{count} <i>{line}</i>", "Pay"])]);
    await match(page, "{title} {posting}\n" + odd);
    await result(page).waitFor();
    assert.deepEqual(await words(page.locator("[data-match-line]")), [odd, "{words} {line}"]);
    assert.deepEqual(await words(page.locator("[data-match-skipped-line]")), ["{count} <i>{line}</i>", "Pay"]);
    assert.deepEqual(await words(page.locator("[data-match-note]")), ["C#: A {skill} note"]);
    assert.equal(await page.textContent("[data-from=visitor] > p"), "Match Jordan Lee to my job posting: {title} {posting}");
    assert.equal(await page.locator("[data-thread] img, [data-thread] i").count(), 0);
    assert.equal(await page.evaluate(() => window.broken), undefined);
    await context.close();
  });

  test("shows the posting's first line, with the rest folded away", async () => {
    const { context, page } = await start([simple]);
    const long = "We are looking for a senior backend developer who enjoys building services for food importers in Seattle";
    for (const [posting, title, folded] of [
      [SHORT, "Senior Backend Developer", true],
      ["\n## **Backend Developer**\nKafka", "Backend Developer", true],
      [long + "\nKafka", "We are looking for a senior backend developer who enjoys building services for…", true],
      ["C#, Kafka, Terraform", "C#, Kafka, Terraform", false],
    ]) {
      await match(page, posting);
      const message = page.locator("[data-from=visitor]").last();
      assert.equal(await message.locator("p").first().textContent(), "Match Jordan Lee to my job posting: " + title);
      assert.equal(await message.locator("details").count(), folded ? 1 : 0);
      if (folded) {
        assert.equal(await message.locator("details p").textContent(), posting.trim());
        assert.equal(await message.locator("details p").isVisible(), false);
      }
      await page.locator("[data-pending]").waitFor({ state: "detached" });
    }
    await context.close();
  });

  test("counts the skipped lines, which can be opened", async () => {
    const { context, page } = await start([varied, simple, matched([line("Kafka")])]);
    for (const expected of [["2 other lines skipped, such as benefits and company details"], ["1 other line skipped"], []]) {
      await match(page);
      await page.locator("[data-pending]").waitFor({ state: "detached" });
      const summary = result(page).last().locator("[data-match-skipped] summary");
      assert.deepEqual(await words(summary), expected);
    }
    await page.locator("[data-match-skipped] summary").first().click();
    assert.equal(await page.getByText("Apply by <b>Friday</b>").isVisible(), true);
    await context.close();
  });
});

describe("after the result", () => {
  test("\"Ask about this\" sends only that line, in the same chat", async () => {
    const { context, page, sent } = await start([simple, { answer: "Yes.", conversationId: "c1", outcome: "Answered" }]);
    await match(page);
    await page.getByRole("button", { name: "Ask about this: Kafka" }).click();
    await page.locator("[data-outcome=Answered]").waitFor();
    assert.deepEqual(sent, [
      { path: "/match", posting: SHORT, conversationId: null },
      { path: "/chat", message: "The posting asks for \"Kafka\". Does Jordan Lee have that?", conversationId: "c1" },
    ]);
    await context.close();
  });

  test("\"Ask about this\" leaves a question that isn't sent yet in the box", async () => {
    const { context, page, sent } = await start([simple, { answer: "Yes.", conversationId: "c1", outcome: "Answered" }, [503, {}]]);
    await match(page);
    await result(page).waitFor();
    await page.fill("[data-question]", "Is Jordan open to travel?");
    await page.getByRole("button", { name: "Ask about this: Kafka" }).click();
    await page.locator("[data-outcome=Answered]").waitFor();
    assert.equal(sent[1].message, "The posting asks for \"Kafka\". Does Jordan Lee have that?");
    assert.equal(await page.inputValue("[data-question]"), "Is Jordan open to travel?");

    // Also when it fails. Then the question from the button is one click away.
    await page.getByRole("button", { name: "Ask about this: Kafka" }).click();
    await page.locator("[data-kind=error]").waitFor();
    assert.equal(await status(page), "The chat can't answer right now. The overview and full resume still work."
      + " There is other text in the box, and the question you sent is kept too. Swap them");
    assert.equal(await page.inputValue("[data-question]"), "Is Jordan open to travel?");
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-question]"), "The posting asks for \"Kafka\". Does Jordan Lee have that?");
    assert.equal(await status(page), "Your other question is kept too. Swap them");
    assert.equal(await focused(page, "[data-question]"), true);
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-question]"), "Is Jordan open to travel?");
    await context.close();
  });

  test("a line that is too long for a question has no such button", async () => {
    const long = (length) => "Kafka ".repeat(100).slice(0, length - 1) + ".";
    const { context, page } = await start([matched([line(long(300)), line(long(301))])]);
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await page.$$eval("[data-match-rows] > li", (rows) => rows.map((row) => row.querySelectorAll("[data-ask]").length)), [1, 0]);
    await context.close();
  });

  test("the next steps are the project that comes up most, contact, and another posting", async () => {
    const { context, page, sent } = await start([
      matched([line("C#", { "C#": ["C#"] }, [by("reporting", "C#"), by("migration", "C#")]), line("Azure SQL", { "Azure SQL": ["Azure SQL"] }, [by("migration", "Azure SQL")])]),
      { answer: "Yes.", conversationId: "c1", outcome: "Answered" }, matched([line("Kafka")])]);
    await match(page);
    await result(page).waitFor();
    assert.equal(await page.getAttribute(".onrecord-match [data-contact]", "href"), "mailto:jordan@example.com");
    await page.getByRole("button", { name: "Tell me about \"Order platform migration\"" }).click();
    await page.locator("[data-outcome=Answered]").waitFor();
    assert.equal(sent[1].message, "Tell me about \"Order platform migration\"");

    // With no project beside any line there is none to ask about.
    await page.getByRole("button", { name: "Match another posting" }).click();
    assert.equal(await page.inputValue("[data-posting]"), "");
    await page.fill("[data-posting]", "Kafka");
    await page.click("[data-match-posting]");
    await result(page).nth(1).waitFor();
    assert.deepEqual(await words(result(page).nth(1).locator(".onrecord-chips li")), ["Contact Jordan Lee about this role", "Match another posting"]);
    await context.close();
  });

  test("the project in the next steps is counted where it is in view", async () => {
    // Four projects are all in view, because "1 more" would take as much room as the fourth.
    const four = line("C#", { "C#": ["C#"] }, ["billing", "reporting", "search", "migration"].map((project) => by(project, "C#")));
    // Of five, only three are, so the fourth and fifth don't count.
    const five = line("Kafka", { "Kafka": ["Kafka"] }, ["billing", "reporting", "search", "signIn", "migration"].map((project) => by(project, "Kafka")));
    const sql = (project) => line("Azure SQL", { "Azure SQL": ["Azure SQL"] }, [by(project, "Azure SQL")]);
    const { context, page } = await start([matched([four, sql("migration")]), matched([five, sql("signIn")])]);
    await match(page);
    await result(page).waitFor();
    assert.equal(await result(page).locator("[data-match-shown] a:visible").count(), 5);
    assert.equal(await page.textContent("[data-match-top]"), "Tell me about \"Order platform migration\"");
    await match(page);
    await result(page).nth(1).waitFor();
    assert.equal(await result(page).nth(1).locator("[data-match-top]").textContent(), "Tell me about \"Billing service\"");
    await context.close();
  });

  test("a question sent while the paste box is open brings the ask box back, and keeps the posting", async () => {
    const { context, page } = await start([simple, { answer: "Yes.", conversationId: "c1", outcome: "Answered" }]);
    await match(page);
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", "Terraform");
    await page.getByRole("button", { name: "Ask about this: Kafka" }).click();
    await page.locator("[data-outcome=Answered]").waitFor();
    assert.equal(await page.isVisible("[data-question]"), true);
    assert.equal(await page.inputValue("[data-posting]"), "Terraform");
    await context.close();
  });
});

describe("when there is no result", () => {
  const nothing = "I couldn't find any requirements in that. Try pasting just the list of what they're looking for.";
  for (const [name, reply, message] of [
    ["nothing was recognised", without("NoRequirements", nothing), nothing],
    ["it was rejected", [400, without("Rejected", "Please paste the posting's text. I can't open links.")], "Please paste the posting's text. I can't open links."],
    ["a limit was reached", [429, without("LimitReached", "You've reached the limit for now.")], "You've reached the limit for now. The overview and full resume still work."],
    ["something in front of the API has a limit", [429, {}], "You've reached the posting limit for now. The overview and full resume still work."],
    ["the API failed", [503, {}], "The chat can't answer right now. Your posting is still in the box. The overview and full resume still work."],
    ["the reply was broken", { outcome: "Matched", requirements: [{ text: 5 }, null], skipped: "x" }, "The chat can't answer right now. Your posting is still in the box. The overview and full resume still work."],
    ["the API couldn't be reached", (route) => route.abort().then(() => true),
      "The chat can't be reached right now. Your posting is still in the box; please try again in a few minutes. The overview and full resume still work."],
  ]) {
    test("because " + name + ", the posting is back in the box with the reason", async () => {
      const { context, page } = await start([reply, simple]);
      await match(page);
      await page.locator("[data-status][data-kind=error]").waitFor();
      assert.equal(await status(page), message);
      assert.equal(await page.inputValue("[data-posting]"), SHORT);
      assert.equal(await focused(page, "[data-posting]"), true);
      assert.equal(await page.locator("[data-thread] > *").count(), 0);
      assert.equal(await page.getAttribute("[data-chat]", "data-state"), "landing");

      await page.click("[data-match-posting]");
      await result(page).waitFor();
      assert.equal(await page.inputValue("[data-posting]"), "");
      assert.equal(await status(page), "");
      await context.close();
    });
  }

  const DOWN = "The chat can't answer right now. The overview and full resume still work."
    + " There is other text in the box, and the posting you sent is kept too. Swap them";
  for (const [name, put] of [
    ["typed", async (page, text) => {
      await page.getByRole("button", { name: "Match another posting" }).click();
      await page.fill("[data-posting]", text);
    }],
    ["pasted into the ask box", async (page, text) => {
      await page.focus("[data-question]");
      await page.keyboard.insertText(text);
    }],
  ]) {
    test("neither posting is lost when another one was " + name + " while it waited", async () => {
      const held = gate();
      const { context, page, sent } = await start([simple, async (route) => { await held.promise; return json(route, 503, {}); }, simple]);
      await match(page);
      await result(page).waitFor();
      await match(page, "Oracle");
      await page.locator("[data-pending]").waitFor();
      await put(page, LONG);
      held.open();
      await page.locator("[data-kind=error]").waitFor();

      // What the visitor may still be typing in stays in the box.
      assert.equal(await page.inputValue("[data-posting]"), LONG);
      assert.equal(await status(page), DOWN);
      await page.click("[data-swap]");
      assert.equal(await page.inputValue("[data-posting]"), "Oracle");
      assert.equal(await status(page), "Your other posting is kept too. Swap them");
      assert.equal(await focused(page, "[data-posting]"), true);

      // The other one takes its turn when this one is matched.
      await page.click("[data-match-posting]");
      await result(page).nth(1).waitFor();
      assert.equal(sent[2].posting, "Oracle");
      await page.click("[data-draft]");
      assert.equal(await page.inputValue("[data-posting]"), LONG);
      assert.equal(await status(page), "");
      await context.close();
    });
  }

  test("the same posting pasted again while it waits is in the box once", async () => {
    const held = gate();
    const { context, page } = await start([simple, async (route) => { await held.promise; return json(route, 503, {}); }]);
    await match(page);
    await result(page).waitFor();
    await match(page, "Oracle");
    await page.locator("[data-pending]").waitFor();
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", "Oracle");
    held.open();
    await page.locator("[data-kind=error]").waitFor();
    assert.equal(await status(page), "The chat can't answer right now. Your posting is still in the box. The overview and full resume still work.");
    await context.close();
  });

  test("a posting without requirements still counts as this chat's", async () => {
    const { context, page, sent } = await start([{ ...without("NoRequirements", nothing), conversationId: "c7" }, simple], { query: "?from=newsletter" });
    await match(page);
    await page.locator("[data-status][data-kind=error]").waitFor();
    await page.click("[data-match-posting]");
    await result(page).waitFor();
    assert.deepEqual(sent.map(({ conversationId, source }) => [conversationId, source]), [[null, "newsletter"], ["c7", undefined]]);
    await context.close();
  });
});

describe("a result is part of the chat", () => {
  const copied = [
    "You: Match Jordan Lee to my job posting: Senior Backend Developer",
    "",
    "Answer: What's on record for this posting",
    "Highlighted words are on Jordan Lee's record. The rest of a line isn't checked, and neither are years of experience.",
    "",
    "Found on record",
    "- C# and .NET (nice to have)",
    "  Matched: C# and .NET.",
    "  Shown by: Order platform migration; Multi-tenant sign-in; Reporting API; 2 more",
    "",
    "Listed, with no project to show it",
    "- Kubernetes",
    "  Matched: Kubernetes.",
    "  Kubernetes: Used occasionally.",
    "",
    "Worth asking about",
    "No match found for these. Ask, and the chat will look further.",
    "- Kafka",
  ].join("\n");
  const reply = matched([
    line("Kafka"),
    line("C# and .NET", { "C#": ["C#"], ".NET": [".NET"] }, ["migration", "signIn", "reporting", "billing", "search"].map((project) => by(project, "C#", ".NET")), true),
    line("Kubernetes", { Kubernetes: ["Kubernetes", "Used occasionally.", LISTED] }),
  ], ["Four weeks of vacation"]);
  const copy = async (page) => {
    await page.click("[data-copy-chat]");
    await page.waitForFunction(() => document.querySelector("[data-status]").textContent === "Chat copied.");
    return page.evaluate(() => navigator.clipboard.readText());
  };

  test("copied as plain text, and the same after coming back", async () => {
    const { context, page } = await start([reply], { permissions: ["clipboard-read", "clipboard-write"] });
    await match(page);
    await result(page).waitFor();
    assert.equal(await copy(page), copied);

    const before = await page.innerText("[data-thread]");
    await page.reload();
    await result(page).waitFor();
    assert.equal(await page.innerText("[data-thread]"), before);
    assert.equal(await copy(page), copied);
    assert.equal(await page.textContent("[data-from=visitor] details p"), SHORT);
    await context.close();
  });

  test("a broken saved result is left out, and the rest of the chat comes back", async () => {
    const { context, page } = await start([reply]);
    await page.evaluate(() => localStorage.setItem("onrecord-chat", JSON.stringify({ version: 1, savedAt: Date.now(), conversationId: "c1", messages: [
      { kind: "match", requirements: "x" }, { kind: "match", requirements: [] }, { kind: "visitor", text: "Hello?" }, { kind: "answer", text: "Hi." }] })));
    await page.reload();
    assert.deepEqual(await words(page.locator("[data-thread] [data-message]")), ["You said:Hello?", "Answer:Hi."]);
    await context.close();
  });

  test("cleared by New chat, and brought back by Undo", async () => {
    const { context, page } = await start([reply]);
    await match(page);
    await result(page).waitFor();
    const before = await page.innerText("[data-thread]");
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", "Terraform");
    await page.click("[data-new-chat]");
    assert.equal(await page.isVisible("[data-question]"), true);
    assert.equal(await page.inputValue("[data-posting]"), "");
    assert.equal(await page.getAttribute("[data-chat]", "data-state"), "landing");

    await page.click("[data-undo]");
    assert.equal(await page.innerText("[data-thread]"), before);
    assert.equal(await page.isVisible("[data-posting]"), true);
    assert.equal(await page.inputValue("[data-posting]"), "Terraform");
    assert.equal(await page.textContent("[data-posting-counter]"), "9 of 8,000 characters");
    await page.click("[data-action=chat]");
    assert.equal(await focused(page, "[data-question]"), true);
    await context.close();
  });

  test("comes back above the paste box, when that is where Undo is pressed", async () => {
    const { context, page } = await start([matched(Array.from({ length: 30 }, (_, index) => line("Requirement " + index)))]);
    await match(page);
    await result(page).waitFor();
    // Coming back to the page shows the latest message, which is where "Back to chat" has to lead as well.
    await page.click("a[href='/resume/']:visible");
    await page.goto(new URL("/", page.url()).href);
    const latest = await page.evaluate(() => window.scrollY);
    assert.ok(latest > 0);

    await page.click("[data-new-chat]");
    await page.click("[data-action=job-match]:visible");
    await page.click("[data-action=chat]");
    await page.click("[data-action=job-match]:visible");
    await page.fill("[data-posting]", "Terraform");
    assert.equal(await status(page), "Chat cleared. Undo");
    await page.click("[data-undo]");
    assert.equal(await status(page), "Chat restored.");
    assert.equal(await result(page).count(), 1);
    assert.equal(await page.inputValue("[data-posting]"), "Terraform");
    assert.equal(await focused(page, "[data-posting]"), true);
    await page.click("[data-action=chat]");
    assert.equal(await page.evaluate(() => window.scrollY), latest);
    await context.close();
  });

  test("a posting over the limit still can't be sent when Undo brings it back into the open paste box", async () => {
    const { context, page, sent } = await start([simple]);
    const long = "Kafka and more ".repeat(550).trim();
    const counted = () => Promise.all([page.textContent("[data-posting-counter]"), page.isDisabled("[data-match-posting]")]);
    await match(page);
    await result(page).waitFor();
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", long);

    // The box can be out of view when "New chat" clears it, and open when Undo is pressed.
    await page.click("[data-action=chat]");
    await page.click("[data-new-chat]");
    assert.deepEqual(await counted(), ["0 of 8,000 characters", false]);
    await page.click("[data-action=job-match]:visible");
    assert.equal(await status(page), "Chat cleared. Undo");
    await page.click("[data-undo]");
    assert.equal(await page.inputValue("[data-posting]"), long);
    assert.deepEqual(await counted(), ["8,249 of 8,000 characters, 249 too many", true]);
    assert.match(await status(page), /^That's over 8,000 characters/);
    await page.$eval("[data-job-form]", (form) => form.requestSubmit());
    assert.equal(sent.length, 1);
    await context.close();
  });

  test("both postings come back when one was waiting and another one was in the box", async () => {
    const { context, page } = await start([simple, () => new Promise(() => {})]);
    await match(page);
    await result(page).waitFor();
    await match(page, "Oracle");
    await page.locator("[data-pending]").waitFor();
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", "Terraform");
    await page.click("[data-new-chat]");
    assert.equal(await page.isHidden("[data-draft]"), true);
    await page.click("[data-undo]");
    assert.equal(await page.inputValue("[data-posting]"), "Terraform");
    assert.equal(await status(page), "Chat restored. Your other posting is kept too. Swap them");
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-posting]"), "Oracle");
    await context.close();
  });

  test("New chat clears a posting that was kept, and Undo leaves a newer one in the box", async () => {
    const { context, page } = await start([simple]);
    await match(page);
    await result(page).waitFor();
    await page.getByRole("button", { name: "Match another posting" }).click();
    await page.fill("[data-posting]", "Oracle");
    await page.click("[data-action=chat]");
    await page.focus("[data-question]");
    await page.keyboard.insertText(LONG);
    await page.click("[data-action=chat]");
    await page.click("[data-new-chat]");
    assert.equal(await page.isHidden("[data-draft]"), true);
    await page.click("[data-action=job-match]:visible");
    assert.equal(await page.inputValue("[data-posting]"), "");
    await page.fill("[data-posting]", "Terraform");
    await page.click("[data-undo]");
    assert.equal(await page.inputValue("[data-posting]"), "Terraform");
    await page.click("[data-swap]");
    assert.equal(await page.inputValue("[data-posting]"), LONG);
    await context.close();
  });

  test("a posting that was still waiting goes back in the paste box", async () => {
    const answered = gate();
    const { context, page } = await start([(route) => answered.promise.then(() => json(route, 200, reply)).catch(() => true)]);
    await match(page);
    await page.locator("[data-pending]").waitFor();
    await page.click("[data-new-chat]");
    await page.click("[data-undo]");
    assert.equal(await page.inputValue("[data-posting]"), SHORT);
    assert.equal(await page.isVisible("[data-posting]"), true);
    assert.equal(await page.inputValue("[data-question]"), "");
    answered.open();
    await page.waitForTimeout(200);
    assert.equal(await result(page).count(), 0);
    await context.close();
  });

  test("announced once by its heading and introduction, and the wait by the status line", async () => {
    const answered = gate();
    const { context, page } = await start([(route) => answered.promise.then(() => json(route, 200, reply))]);
    await match(page);
    await page.locator("[data-pending]").waitFor();
    assert.equal(await status(page), "Checking Jordan Lee's record…");
    assert.equal(await focused(page, "[data-question]"), true);
    answered.open();
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent !== "");
    assert.equal(await page.textContent("[data-announcer]"),
      "Answer: What's on record for this posting. Highlighted words are on Jordan Lee's record. The rest of a line isn't checked, and neither are years of experience.");
    assert.equal(await status(page), "");
    await context.close();
  });

  test("sent with the link's tag when it starts the chat, and with the human check's token", async () => {
    let posts = 0;
    const requests = [];
    const { context, page } = await open(browser, (route, request) => {
      const path = new URL(request.url()).pathname;
      if (path === "/match") {
        posts++;
        requests.push({ ...request.postDataJSON(), token: request.headers()["x-onrecord-session"] });
        return posts === 1 ? json(route, 401, { answer: "" }) : json(route, 200, reply);
      }
      if (path === "/chat/challenge") {
        // salt "s" + 0 hashes to this, so the puzzle is solved at once.
        return json(route, 200, { algorithm: "SHA-256", challenge: "ec18eac8d758b1eba52d3c10d39adc6dd9806472cb4ae069635d383d9086a513", salt: "s", maxnumber: 10, signature: "sig" });
      }
      return path === "/chat/session" ? json(route, 200, { token: "t" + posts, expiresAt: new Date(Date.now() + 3600000).toISOString() }) : undefined;
    }, { query: "?from=newsletter" });
    await match(page);
    await result(page).waitFor();
    assert.equal(posts, 2);
    assert.equal(requests[1].token, "t1");
    assert.equal(requests[1].source, "newsletter");
    await match(page);
    await result(page).nth(1).waitFor();
    assert.deepEqual([requests[2].conversationId, requests[2].source], ["c1", undefined]);
    await context.close();
  });

  test("seen by a site's own hooks", async () => {
    const { context, page, sent } = await start([reply]);
    await page.evaluate(() => {
      window.seen = [];
      OnRecordChat.on("beforeSend", (request) => { window.seen.push(new URL(request.url, location.href).pathname); request.body.extra = "x"; });
      OnRecordChat.on("afterAnswer", (element, response) => { window.seen.push(element.getAttribute("data-outcome"), response.requirements.length); });
    });
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await page.evaluate(() => window.seen), ["/match", "Matched", 3]);
    assert.equal(sent[0].extra, "x");
    await context.close();
  });

  test("on touch screens the keyboard stays closed after sending", async () => {
    const { context, page } = await start([reply], { viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    await page.tap("[data-action=job-match]:visible");
    await page.fill("[data-posting]", SHORT);
    await page.tap("[data-match-posting]");
    await result(page).waitFor();
    assert.equal(await focused(page, "[data-thread]"), true);
    await context.close();
  });
});

describe("on every screen", () => {
  const wide = "Senior engineers who have worked with Microsoft Azure SQL in a very_long_name_without_any_spaces_that_a_posting_can_have_in_it";
  const reply = matched([
    line(wide, { "Azure SQL": ["Azure SQL"] }, [by("migration", "Azure SQL"), { ...by("reporting", "Azure SQL"), title: "A project with a title that is much longer than a phone is wide, as some of them are" }], true),
    line("Kafka"),
  ], [wide]);

  for (const [name, viewport] of [["phone", { width: 390, height: 844 }], ["phone on its side", { width: 667, height: 375 }], ["desktop", { width: 1280, height: 800 }]]) {
    test("nothing is cut off, and the whole paste box can be reached (" + name + ")", async () => {
      const { context, page } = await start([reply], { viewport, hasTouch: name !== "desktop", isMobile: name !== "desktop" });
      const sideways = () => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      await match(page, LONG);
      await result(page).waitFor();
      await page.locator("[data-match-skipped] summary").click();
      assert.equal(await sideways(), 0);
      assert.ok(await page.$$eval("[data-match-rows] *", (all) => all.every((element) => element.getBoundingClientRect().right <= window.innerWidth)));

      await page.getByRole("button", { name: "Match another posting" }).click();
      await page.fill("[data-posting]", LONG);
      assert.equal(await sideways(), 0);
      const inView = (selector) => page.locator(selector).evaluate((element) => {
        element.scrollIntoView({ block: "center" });
        const { top, bottom } = element.getBoundingClientRect();
        return top >= 0 && bottom <= window.innerHeight;
      });
      for (const selector of ["[data-job-form] h2", "[data-match-posting]", ".onrecord-notice[data-when=job]"]) {
        assert.equal(await inView(selector), true, selector);
      }
      await context.close();
    });
  }

  test("controls are big enough to tap", async () => {
    const { context, page } = await start([matched([line("C#", { "C#": ["C#"] }, ["migration", "signIn", "reporting", "billing", "search"].map((project) => by(project, "C#"))), line("Kafka")], ["Pay"])],
      { viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    const small = (selector) => page.$$eval(selector, (all) => all.filter((element) => element.getClientRects().length && element.getBoundingClientRect().height < 44)
      .map((element) => element.textContent.trim()));
    await page.click("[data-action=job-match]:visible");
    assert.deepEqual(await small("[data-job-form] button"), []);
    await page.fill("[data-posting]", SHORT);
    await page.click("[data-match-posting]");
    await result(page).waitFor();
    assert.deepEqual(await small("[data-thread] a, [data-thread] button, [data-thread] summary"), []);
    await context.close();
  });

  for (const colorScheme of ["light", "dark"]) {
    test("text stands out from what is behind it in the " + colorScheme + " theme", async () => {
      const { context, page } = await start([matched([
        line("C# on Kubernetes", { "C#": ["C#"], Kubernetes: ["Kubernetes", "Used occasionally.", LISTED] }, [by("migration", "C#")], true), line("Kafka")], ["Pay"])], { colorScheme });
      const faint = () => page.evaluate(() => {
        const numbers = (colour) => colour.match(/[\d.]+/g).map(Number);
        const luminance = (colour) => numbers(colour).slice(0, 3).map((value) => value / 255)
          .map((value) => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4)
          .reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0);
        const behind = (element) => {
          const { backgroundColor } = getComputedStyle(element);
          return numbers(backgroundColor)[3] === 0 ? behind(element.parentElement) : backgroundColor;
        };
        return [...document.querySelectorAll("main *")].filter((element) => element.getClientRects().length && !element.closest(".onrecord-visually-hidden, :disabled")
          && [...element.childNodes].some((node) => node.nodeType === Node.TEXT_NODE && node.nodeValue.trim())).filter((element) => {
          const [low, high] = [luminance(getComputedStyle(element).color), luminance(behind(element))].sort((a, b) => a - b);
          return (high + 0.05) / (low + 0.05) < 4.5;
        }).map((element) => element.textContent.trim());
      });
      await page.click("[data-action=job-match]:visible");
      await page.fill("[data-posting]", "Kafka ".repeat(1500));
      assert.deepEqual(await faint(), []);
      await page.fill("[data-posting]", SHORT);
      await page.click("[data-match-posting]");
      await result(page).waitFor();
      assert.deepEqual(await faint(), []);
      await context.close();
    });
  }

  test("the marked words and the button keep an edge when colours are forced", async () => {
    const { context, page } = await start([simple], { forcedColors: "active" });
    await match(page);
    await result(page).waitFor();
    assert.equal(await page.$eval("mark", (mark) => getComputedStyle(mark).textDecorationLine), "underline");
    await page.getByRole("button", { name: "Match another posting" }).click();
    assert.equal(await page.$eval("[data-match-posting]", (button) => getComputedStyle(button).borderTopStyle), "solid");
    await context.close();
  });
});

describe("a site's own wording", () => {
  const template = (html, name, change) => html.replace(new RegExp('<template data-template="' + name + '">[\\s\\S]*?</template>'), change);

  test("does without any part that it leaves out", async () => {
    const all = ["migration", "signIn", "reporting", "billing", "search"].map((project) => by(project, "C#"));
    const { context, page } = await start([matched([line("C#", { "C#": ["C#", "Main language."] }, all), line("Kafka", {}, [], true)], ["Pay"])], { edit: (html) => {
      const part = (name, inner) => '<template data-template="' + name + '">' + inner + "</template>";
      html = template(html, "posting", () => part("posting", "<p>My posting: {title}</p>"));
      html = template(html, "match", () => part("match", ["found", "listed", "open"].map((group) => '<div data-match-group="' + group + '"><ol data-match-rows></ol></div>').join("")));
      return template(html, "match-row", () => part("match-row", "<li><p data-match-line><b data-match-text></b></p><p data-match-shown><i data-match-project>{title}, </i></p></li>"));
    } });
    await match(page);
    await result(page).waitFor();
    // Without "more" nothing folds, so no project goes missing.
    assert.deepEqual(await words(page.locator("[data-message]")), ["You said:My posting: Senior Backend Developer",
      "Answer:C#Order platform migration, Multi-tenant sign-in, Reporting API, Billing service, Product search, Kafka"]);
    assert.deepEqual(await words(page.locator("mark")), ["C#"]);
    await context.close();
  });

  test("can put its words in a button's text and on a repeated part itself", async () => {
    const two = matched([line("C#", { "C#": ["C#"] }, [by("migration", "C#"), by("signIn", "C#")]), line("Kafka " + "and more ".repeat(5).trim())]);
    const { context, page, sent } = await start([two, { conversationId: "c1", answer: "Yes.", sources: [], outcome: "Answered" }],
      { values: { maxQuestionLength: "30" }, edit: (html) => template(html, "match-row", () => '<template data-template="match-row"><li><p data-match-line><b data-match-text></b></p>'
        + '<p data-match-shown><i data-match-project aria-label="Project: {title}">{title}</i></p><button type="button" data-ask>Any work with {line}?</button></li></template>') });
    await match(page);
    await result(page).waitFor();
    assert.deepEqual(await page.locator("[data-match-project]").evaluateAll((all) => all.map((element) => element.getAttribute("aria-label"))),
      ["Project: Order platform migration", "Project: Multi-tenant sign-in"]);
    // The button's text is what it asks, so that has to fit in a question too.
    assert.deepEqual(await words(page.locator("[data-match-rows] [data-ask]")), ["Any work with C#?"]);
    await page.click("[data-match-rows] [data-ask]");
    await page.getByText("Yes.").waitFor();
    assert.equal(sent[1].message, "Any work with C#?");
    await context.close();
  });

  for (const [name, missing, edit] of [
    ["a group", 'match: [data-match-group="listed"] [data-match-rows]', (html) => html.replace('data-match-group="listed"', "")],
    ["a template", "match-row: [data-match-line] [data-match-text]", (html) => template(html, "match-row", "")],
  ]) {
    test("without " + name + ", the chip asks in the chat and the console says why", async () => {
      const logged = [];
      const { context, page } = await start([simple], { edit });
      // Chromium has an error of its own here: no human check is set up, so asking for one gives a 404.
      page.on("console", (message) => message.type() === "error" && !message.text().startsWith("Failed to load") && logged.push(message.text()));
      await page.reload();
      await page.click("[data-action=job-match]:visible");
      assert.equal(await focused(page, "[data-question]"), true);
      assert.equal(await page.isHidden("[data-job-form]"), true);
      assert.deepEqual(logged.map((text) => text.includes(missing)), [true]);
      await context.close();
    });
  }
});

test("a site's page from before the paste box still asks in the chat", async () => {
  const { context, page } = await start([simple], { edit: (html) => html
    .replace(/<form class="onrecord-job"[\s\S]*?<\/form>/, "")
    .replace(/<template[\s\S]*<\/template>/, "")
    .replace(/<button[^>]*data-draft[^>]*>[^<]*<\/button>/, "")
    .replace(/ data-when="\w+"/g, "")
    .replace("data-action=\"job-match\"", "$& data-placeholder=\"Paste the key requirements\"") });
  await page.click("[data-action=job-match]:visible");
  assert.equal(await focused(page, "[data-question]"), true);
  assert.equal(await page.getAttribute("[data-question]", "placeholder"), "Paste the key requirements");
  await page.keyboard.insertText(LONG);
  assert.equal(await page.inputValue("[data-question]"), LONG.slice(0, 1000));
  await context.close();
});
