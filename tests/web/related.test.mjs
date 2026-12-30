// The work that AI picked for the lines of a job posting: how it is shown, and that nobody can take it for more than it is. The API is a
// fake one that answers in the shape of POST /match.
import { after, before, describe, test } from "node:test";
import assert from "node:assert/strict";
import {
  by, closeBrowser, focused, line, LISTED, match, matched, openBrowser, result, start, words,
} from "./match-harness.mjs";

before(openBrowser);
after(closeBrowser);

const contoso = { kind: "role", title: "Contoso Ltd.", anchor: "role-contoso", skills: [] };
const signInQuote = "Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.";
const pick = (link, skills, sources, quote = null, notes = []) => ({ link, skills, quote, sources, notes });
const withRelated = (requirement, ...related) => ({ ...requirement, related });

const okta = withRelated(line("Experience with Okta", {}, [], true), pick("closest", ["OpenID Connect"], [by("signIn", "OpenID Connect")], signInQuote));
const flags = withRelated(line("Gradual releases with feature flags"), pick("related", [], [by("migration")], "Released in stages behind feature flags."));
const kafka = withRelated(line("Kafka"));
const identity = withRelated(line("C# and identity management", { "C#": ["C#"] }, [by("migration", "C#")]), pick("related", ["OpenID Connect"], [by("signIn", "OpenID Connect")], signInQuote));
const operators = withRelated(line("Kubernetes operators", { Kubernetes: ["Kubernetes", null, LISTED] }), pick("closest", ["Docker"], [by("billing", "Docker")]));
const years = withRelated(line("5+ years of backend work"), pick("related", [], [{ ...contoso, title: "Contoso Ltd., 2018 to now" }]));

const row = (page, text) => page.locator("[data-match-rows] > li").filter({ hasText: text });
const picks = (page, text) => words(row(page, text).locator("[data-match-related]"));
const AI = "Highlighted words are on Jordan Lee's record. For the rest of each line, AI points to related work, quoted word for word. "
  + "\"Closest on record\" means similar, not the same, so ask to see how close it is.";
const NO_AI = "Highlighted words are on Jordan Lee's record. The rest of a line isn't checked, and neither are years of experience.";

async function show(requirements, options) {
  const opened = await start([matched(requirements), { conversationId: "c1", answer: "Yes.", sources: [], outcome: "Answered" }], options);
  await match(opened.page);
  await result(opened.page).waitFor();
  return opened;
}

describe("what AI picked for a line", () => {
  test("is in the line's own group, and lines with nothing else get a group that says so", async () => {
    const { context, page } = await show([kafka, okta, flags, identity, operators]);
    assert.deepEqual(await page.$$eval("[data-match-group]", (all) => all.map((group) => [
      group.querySelector("h3").textContent, group.querySelector("h3 + p")?.textContent ?? null,
      ...[...group.querySelectorAll("[data-match-text]")].map((line) => line.textContent),
    ])), [
      ["Found on record", null, "C# and identity management"],
      ["Related on record", "No matching words here, so AI picked these.", "Gradual releases with feature flags", "Experience with Okta"],
      ["Listed, with no project to show it", null, "Kubernetes operators"],
      ["Worth asking about", "No match found for these. Ask, and the chat will look further.", "Kafka"],
    ]);

    // Only the posting's own words are marked. A pick is never one of them.
    assert.deepEqual(await words(page.locator("mark")), ["C#", "Kubernetes"]);
    await context.close();
  });

  test("has its label, the skills, the projects and one sentence from the record", async () => {
    const { context, page } = await show([okta, flags, years]);
    assert.deepEqual(await picks(page, "Okta"), ["Closest on record, picked by AI: OpenID Connect Multi-tenant sign-in “" + signInQuote + "”"]);
    assert.deepEqual(await picks(page, "feature flags"), ["Related, picked by AI: Order platform migration “Released in stages behind feature flags.”"]);
    assert.deepEqual(await picks(page, "5+ years"), ["Related, picked by AI: Contoso Ltd., 2018 to now"]);
    assert.deepEqual(await page.locator("[data-match-related] a").evaluateAll((links) => links.map((link) => link.getAttribute("href"))),
      ["https://jordan.example/resume/#project-order-platform-migration", "https://jordan.example/resume/#role-contoso", "https://jordan.example/resume/#project-tenant-authorization"]);
    await context.close();
  });

  test("shows three projects, or two for the closest work, and the rest on request", async () => {
    const all = ["signIn", "migration", "reporting", "billing", "search"].map((project) => by(project, "OpenID Connect"));
    const { context, page } = await show([
      withRelated(line("Single sign-on"), pick("related", ["OpenID Connect"], all, signInQuote)),
      withRelated(line("Okta"), pick("closest", ["OpenID Connect"], all)),
      withRelated(line("Auth0"), pick("closest", ["OpenID Connect"], all.slice(0, 3), signInQuote)),
    ]);
    const visible = (text) => row(page, text).locator("[data-match-project]:visible").count();
    // Three are all shown, because "1 more" takes as much room as the project itself.
    assert.deepEqual([await visible("Single sign-on"), await visible("Okta"), await visible("Auth0")], [3, 2, 3]);
    assert.deepEqual(await words(page.locator("[data-match-quote]")), ["From the first: “" + signInQuote + "”", "From the first: “" + signInQuote + "”"]);

    await page.getByRole("button", { name: "3 more for: Okta", exact: true }).click();
    assert.equal(await visible("Okta"), 5);
    assert.equal(await page.evaluate(() => document.activeElement.textContent), "Reporting API");
    assert.equal(await visible("Single sign-on"), 3);
    await context.close();
  });

  test("says which skill a project shows, and which has none", async () => {
    const { context, page } = await show([
      withRelated(line("Any relational database"), pick("related", ["SQL Server", "Azure SQL"], [by("reporting", "SQL Server"), by("migration", "Azure SQL")], "Wrote queries.")),
      withRelated(line("Containers"), pick("related", ["Docker", "Kubernetes"], [by("billing", "Docker")], null, [{ skill: "Docker", note: "Since 2021." }, { skill: "Kubernetes", note: "Used occasionally." }])),
      withRelated(line("Nomad"), pick("closest", ["Kubernetes"], [])),
    ]);
    assert.deepEqual(await words(row(page, "relational").locator("[data-match-project]")), ["Reporting API (SQL Server)", "Order platform migration (Azure SQL)"]);
    assert.deepEqual(await words(row(page, "Containers").locator("[data-match-project]")), ["Billing service"]);
    assert.deepEqual(await words(row(page, "Containers").locator("[data-match-note]")), ["Docker: Since 2021.", "Kubernetes: listed, with no project to show it. Used occasionally."]);
    assert.deepEqual(await picks(page, "Nomad"), ["Closest on record, picked by AI: Kubernetes Kubernetes: listed, with no project to show it."]);
    await context.close();
  });

  test("shows the record's own text as text", async () => {
    const markup = "Wrote <b>{line}</b> & {skills}.";
    const { context, page } = await show([withRelated(line("Kafka"), pick("closest", ["<i>{quote}</i>"], [{ ...by("signIn"), title: "{quote} {line}" }], markup)),
      line("C#", { "C#": ["C#"] }, [{ ...by("migration", "C#"), title: "{line} {words}" }])]);
    assert.deepEqual(await picks(page, "Kafka"), ["Closest on record, picked by AI: <i>{quote}</i> {quote} {line} “" + markup + "” <i>{quote}</i>: listed, with no project to show it."]);
    assert.equal(await page.locator("[data-match-related] :is(b, i)").count(), 0);
    assert.deepEqual(await words(row(page, "C#").locator("[data-match-project]")), ["{line} {words}"]);
    await context.close();
  });

  test("leaves out what isn't complete", async () => {
    const { context, page } = await show([
      withRelated(line("Kafka"), null, pick("same", ["Redis"], []), pick("closest", [], []), pick("related", [], [], "A sentence from nowhere.")),
      withRelated(line("Okta"), pick("closest", ["OpenID Connect", 5], [{ kind: "page", title: "x", anchor: "x" }], signInQuote, [null, { skill: "OpenID Connect" }])),
    ]);
    assert.deepEqual(await words(page.locator("[data-match-group=open] [data-match-text]")), ["Kafka"]);
    assert.deepEqual(await picks(page, "Okta"), ["Closest on record, picked by AI: OpenID Connect OpenID Connect: listed, with no project to show it."]);
    await context.close();
  });

  test("never puts a sentence under another project than its own", async () => {
    const broken = { ...by("signIn", "OpenID Connect"), anchor: "" };
    const others = [by("billing", "OpenID Connect"), by("search", "OpenID Connect")];
    const { context, page } = await show([
      withRelated(line("Okta"), pick("closest", ["OpenID Connect"], [broken, ...others], signInQuote)),
      withRelated(line("Auth0"), pick("closest", ["OpenID Connect"], [by("signIn", "OpenID Connect"), { ...others[0], anchor: "" }, others[1]], signInQuote)),
    ]);
    for (const again of [false, true]) {
      if (again) {
        await page.reload();
      }
      assert.deepEqual(await picks(page, "Okta"), ["Closest on record, picked by AI: OpenID Connect Billing service Product search"]);
      assert.deepEqual(await words(row(page, "Auth0").locator("[data-match-quote]")), ["From the first: “" + signInQuote + "”"]);
    }
    await context.close();
  });
});

describe("the introduction", () => {
  test("says what AI did, also when it found nothing", async () => {
    const { context, page } = await show([kafka]);
    assert.deepEqual(await words(page.locator("[data-match-intro] p")), [AI]);
    assert.equal(await page.locator("[data-match-unread]").count(), 0);
    await page.waitForFunction(() => document.querySelector("[data-announcer]").textContent !== "");
    assert.equal(await page.textContent("[data-announcer]"), "Answer: What's on record for this posting. " + AI);
    await context.close();
  });

  test("says that the rest isn't checked when AI looked at no line, and no line says it again", async () => {
    const { context, page } = await show([{ ...line("Kafka"), related: null }, line("C#", { "C#": ["C#"] }, [by("migration", "C#")])]);
    assert.deepEqual(await words(page.locator("[data-match-intro] p")), [NO_AI]);
    assert.deepEqual(await page.$$eval("[data-match-group] h3", (all) => all.map((heading) => heading.textContent)), ["Found on record", "Worth asking about"]);
    assert.equal(await page.locator("[data-match-unread]").count(), 0);
    await context.close();
  });

  test("leaves it to the line when AI didn't get to that one", async () => {
    const { context, page } = await show([okta, { ...line("Kafka"), related: null }, { ...line("C#", { "C#": ["C#"] }, [by("migration", "C#")]), related: null }]);
    assert.deepEqual(await words(page.locator("[data-match-intro] p")), [AI]);
    assert.deepEqual(await words(page.locator("[data-match-rows] > li").filter({ has: page.locator("[data-match-unread]") }).locator("[data-match-text], [data-match-unread]")),
      ["C#", "AI didn't get to this line.", "Kafka", "AI didn't get to this line."]);
    await context.close();
  });

  test("puts all of the jobs behind a line about years in one row", async () => {
    const jobs = [["Contoso Ltd., 2018 to now", "contoso"], ["Fabrikam, Inc., 2015 to 2018", "fabrikam"], ["Northwind, 2009 to 2015", "northwind"]]
      .map(([title, id]) => ({ kind: "role", title, anchor: "role-" + id, skills: [] }));
    const { context, page } = await show([withRelated(line("Fifteen years in software"), pick("related", [], jobs))]);
    assert.deepEqual(await picks(page, "Fifteen years"), ["Related, picked by AI: Contoso Ltd., 2018 to now Fabrikam, Inc., 2015 to 2018 Northwind, 2009 to 2015"]);
    assert.deepEqual(await page.$$eval("[data-match-related] a", (links) => links.map((link) => link.getAttribute("href"))),
      ["contoso", "fabrikam", "northwind"].map((id) => "https://jordan.example/resume/#role-" + id));
    await context.close();
  });
});

describe("the next question", () => {
  // Asked for "close" work about a line that the record does show, the chat answers that it is something else.
  const RELATED = "What has Jordan Lee done along those lines, such as ";
  const CLOSEST = "What has Jordan Lee done that's close, such as ";

  for (const [name, requirement, work, question = RELATED] of [
    ["the closest skill", okta, "OpenID Connect", CLOSEST],
    ["the closest project, when only a sentence was picked", withRelated(line("Blue-green releases"), pick("closest", [], [by("migration")], "Released in stages.")), "Order platform migration", CLOSEST],
    ["the related skill", withRelated(line("Company sign-in"), pick("related", ["OpenID Connect"], [by("signIn")])), "OpenID Connect"],
    ["both skills", withRelated(line("Company sign-in"), pick("related", ["OpenID Connect", "Entra ID"], [by("signIn")])), "OpenID Connect and Entra ID"],
    ["the project, when only a sentence was picked", flags, "Order platform migration"],
    ["the employer, when the sentence is about a role", withRelated(line("SaaS products"), pick("related", [], [contoso], "Works on a SaaS product.")), "Contoso Ltd."],
    ["the related work, when there is closest work too", withRelated(line("Sign-in"), pick("related", ["OpenID Connect"], [by("signIn")]), pick("closest", ["Entra ID"], [])), "OpenID Connect"],
  ]) {
    test("names " + name, async () => {
      const { context, page, sent } = await show([requirement]);
      await page.getByRole("button", { name: "Ask about this: " + requirement.text }).click();
      await page.locator("[data-outcome=Answered]").waitFor();
      assert.equal(sent[1].message, "The posting asks for \"" + requirement.text + "\". " + question + work + "?");
      await context.close();
    });
  }

  for (const [name, requirement] of [["AI found nothing", kafka], ["AI only picked a job for a line about years", years], ["AI didn't get to the line", line("Terraform")]]) {
    test("is the usual one when " + name, async () => {
      const { context, page, sent } = await show([requirement]);
      await page.click("[data-match-rows] [data-ask]");
      await page.locator("[data-outcome=Answered]").waitFor();
      assert.equal(sent[1].message, "The posting asks for \"" + requirement.text + "\". Does Jordan Lee have that?");
      await context.close();
    });
  }

  test("counts the projects that AI picked for the chip, once for each line", async () => {
    const both = withRelated(line("C# and sign-in", { "C#": ["C#"] }, [by("migration", "C#")]), pick("related", ["OpenID Connect"], [by("migration", "OpenID Connect")]));
    const { context, page } = await show([both, okta, withRelated(line("Auth0"), pick("closest", ["OpenID Connect"], [by("signIn", "OpenID Connect")])), years]);
    assert.equal(await page.textContent("[data-match-top]"), "Tell me about \"Multi-tenant sign-in\"");
    await context.close();
  });

  test("has no chip for a job", async () => {
    const { context, page } = await show([years]);
    assert.equal(await page.locator("[data-match-top]").count(), 0);
    await context.close();
  });
});

describe("the labels stay with it", () => {
  const copied = [
    "Answer: What's on record for this posting",
    AI,
    "",
    "Found on record",
    "- C# and identity management",
    "  Matched: C#.",
    "  Shown by: Order platform migration",
    "  Related, picked by AI: OpenID Connect Multi-tenant sign-in",
    "  “" + signInQuote + "”",
    "",
    "Related on record",
    "No matching words here, so AI picked these.",
    "- Experience with Okta (nice to have)",
    "  Closest on record, picked by AI: OpenID Connect Multi-tenant sign-in",
    "  “" + signInQuote + "”",
    "",
    "Worth asking about",
    "No match found for these. Ask, and the chat will look further.",
    "- Terraform",
    "  AI didn't get to this line.",
  ].join("\n");

  test("in a copied chat, and after coming back", async () => {
    const { context, page } = await show([okta, identity, { ...line("Terraform"), related: null }], { permissions: ["clipboard-read", "clipboard-write"] });
    const copy = async () => {
      await page.click("[data-copy-chat]");
      await page.waitForFunction(() => document.querySelector("[data-status]").textContent === "Chat copied.");
      const text = await page.evaluate(() => navigator.clipboard.readText());
      return text.slice(text.indexOf("Answer:"));
    };
    assert.equal(await copy(), copied);
    const before = await page.innerText("[data-thread]");
    await page.reload();
    await result(page).waitFor();
    assert.equal(await page.innerText("[data-thread]"), before);
    assert.equal(await copy(), copied);
    await context.close();
  });

  test("after New chat and Undo", async () => {
    const { context, page } = await show([okta, identity]);
    const before = await page.innerText("[data-thread]");
    await page.locator("[data-new-chat]:visible").first().click();
    assert.equal(await result(page).count(), 0);
    await page.getByRole("button", { name: "Undo" }).click();
    await result(page).waitFor();
    assert.equal(await page.innerText("[data-thread]"), before);
    await context.close();
  });
});

describe("the notice under the paste box", () => {
  for (const [name, values, expected] of [
    ["says what AI does when it is on", { relatedWork: "on" }, /by matching words, and by an AI that can only point to things on the record\. It can miss things or show a loose link\./],
    ["doesn't speak of AI when it is off", { relatedWork: "off" }, /^Compared with Jordan Lee's public record by matching words, so it can miss things\./],
  ]) {
    test(name, async () => {
      const { context, page } = await start([matched([kafka])], { values });
      await page.click("[data-action=job-match]:visible");
      const notices = await words(page.locator(".onrecord-notice:visible"));
      assert.equal(notices.length, 1);
      assert.match(notices[0], expected);
      await page.getByRole("button", { name: "Back to chat" }).click();
      assert.match((await words(page.locator(".onrecord-notice:visible"))).join(), /^An AI assistant that answers only from/);
      await context.close();
    });
  }
});

describe("on every screen", () => {
  const long = "a_very_long_name_without_any_spaces_that_a_record_can_have_in_it_and_that_is_wider_than_a_phone";
  const wide = [
    withRelated(line("Experience with " + long), pick("closest", [long, "OpenID Connect"],
      ["signIn", "migration", "reporting", "billing"].map((project) => by(project, long, "OpenID Connect")), "Built " + long + " for a customer.", [{ skill: long, note: "Used " + long + "." }])),
    identity, operators, { ...line("Terraform"), related: null }, years,
  ];

  for (const [name, viewport] of [["phone", { width: 390, height: 844 }], ["desktop", { width: 1280, height: 800 }]]) {
    test("nothing is cut off, and it can be tapped (" + name + ")", async () => {
      const { context, page } = await show(wide, { viewport, hasTouch: name === "phone", isMobile: name === "phone" });
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), 0);
      assert.ok(await page.$$eval("[data-match-rows] *", (all) => all.every((element) => element.getBoundingClientRect().right <= window.innerWidth)));
      if (name === "phone") {
        assert.deepEqual(await page.$$eval("[data-match-related] a, [data-match-related] button", (all) => all.filter((element) => element.getClientRects().length
          && element.getBoundingClientRect().height < 44).map((element) => element.textContent)), []);
      }
      await context.close();
    });
  }

  test("works by keyboard, line by line", async () => {
    const all = ["signIn", "migration", "reporting", "billing"].map((project) => by(project, "OpenID Connect"));
    const { context, page } = await show([withRelated(line("Okta"), pick("closest", ["OpenID Connect"], all, signInQuote)), kafka]);
    await page.getByRole("button", { name: "Ask about this: Okta" }).focus();
    const passed = [];
    for (let i = 0; i < 4; i++) {
      await page.keyboard.press("Tab");
      passed.push(await page.evaluate(() => document.activeElement.getAttribute("aria-label") ?? document.activeElement.textContent));
    }
    assert.deepEqual(passed, ["Multi-tenant sign-in", "Order platform migration", "2 more for: Okta", "Ask about this: Kafka"]);
    await page.getByRole("button", { name: "2 more for: Okta" }).focus();
    await page.keyboard.press("Enter");
    assert.equal(await focused(page, "[data-match-related] a"), true);
    assert.equal(await page.evaluate(() => document.activeElement.textContent), "Reporting API");
    await context.close();
  });

  for (const options of [{ colorScheme: "light" }, { colorScheme: "dark" }]) {
    test("text stands out from what is behind it in the " + options.colorScheme + " theme", async () => {
      const { context, page } = await show(wide, options);
      assert.deepEqual(await page.evaluate(() => {
        const numbers = (colour) => colour.match(/[\d.]+/g).map(Number);
        const luminance = (colour) => numbers(colour).slice(0, 3).map((value) => value / 255)
          .map((value) => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4)
          .reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0);
        const behind = (element) => {
          const { backgroundColor } = getComputedStyle(element);
          return numbers(backgroundColor)[3] === 0 ? behind(element.parentElement) : backgroundColor;
        };
        return [...document.querySelectorAll("[data-match-related] *, [data-match-unread], [data-match-intro] *")].filter((element) => element.getClientRects().length).filter((element) => {
          const [low, high] = [luminance(getComputedStyle(element).color), luminance(behind(element))].sort((a, b) => a - b);
          return (high + 0.05) / (low + 0.05) < 4.5;
        }).map((element) => element.textContent.trim());
      }), []);
      await context.close();
    });
  }

  test("the closest work has a dashed edge, also when colours are forced", async () => {
    for (const forcedColors of ["none", "active"]) {
      const { context, page } = await show([okta, flags], { forcedColors });
      const edge = (text) => row(page, text).locator("[data-match-related] a").evaluate((link) => [getComputedStyle(link).borderTopStyle, getComputedStyle(link).borderTopWidth]);
      assert.deepEqual([await edge("Okta"), await edge("feature flags")], [["dashed", "1px"], ["solid", "1px"]]);
      await context.close();
    }
  });
});

describe("a site's own wording", () => {
  const without = (html, ...parts) => parts.reduce((html, part) => {
    const next = html.replace(part, "");
    assert.notEqual(next, html);
    return next;
  }, html);

  test("from before AI looked at the lines shows the matching words only, as before", async () => {
    const { context, page, sent } = await show([okta, identity, { ...line("Terraform"), related: null }], { edit: (html) => without(html,
      /<section data-match-group="related">[\s\S]*?<\/section>/, /<div class="onrecord-related" data-match-related>[\s\S]*?\n {6}<\/div>/,
      /<p[^>]*data-match-unread>.*?<\/p>/, /<p[^>]*data-match-with-ai>.*?<\/p>/, / data-match-without-ai/, /\s+data-ask-related='[^']*'/, /\s+data-ask-closest='[^']*'/) });
    assert.deepEqual(await page.$$eval("[data-match-group]", (all) => all.map((group) => [group.querySelector("h3").textContent, ...[...group.querySelectorAll("[data-match-text]")].map((line) => line.textContent)])),
      [["Found on record", "C# and identity management"], ["Worth asking about", "Terraform", "Experience with Okta"]]);
    assert.deepEqual(await words(page.locator("[data-match-intro] p")), [NO_AI]);
    assert.doesNotMatch(await page.innerText("[data-outcome=Matched]"), /AI/);
    await page.getByRole("button", { name: "Ask about this: Experience with Okta" }).click();
    await page.locator("[data-outcome=Answered]").waitFor();
    assert.equal(sent[1].message, "The posting asks for \"Experience with Okta\". Does Jordan Lee have that?");
    await context.close();
  });

  test("shows all projects when it has no button for the rest", async () => {
    const all = ["signIn", "migration", "reporting", "billing", "search"].map((project) => by(project, "OpenID Connect"));
    const { context, page } = await show([withRelated(line("Okta"), pick("closest", ["OpenID Connect"], all))],
      { edit: (html) => html.replace(/<li data-match-more>.*?<\/li>/g, "") });
    assert.equal(await page.locator("[data-match-related] a:visible").count(), 5);
    await context.close();
  });
});
