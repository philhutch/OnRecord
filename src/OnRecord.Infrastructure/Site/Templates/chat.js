// OnRecord reference chat front end. Design: docs/web-front-end.md; hooks and settings: docs/chat-front-end.md.
//
// Behaviour only. It finds elements by data- attributes, never by class, tag order or position, and never sets
// styles: it toggles `hidden`, `disabled` and data- attributes that the stylesheet keys off. Load it without `defer`
// in <head>, so the saved light or dark theme is applied before the page paints; the rest waits for the page.
(function () {
  "use strict";

  var THEME_KEY = "onrecord-theme";
  var CHAT_KEY = "onrecord-chat";
  var DAY_MS = 24 * 60 * 60 * 1000;
  // A list item in an answer. Set here, before start() can run and restore a saved chat.
  var BULLET = /^\s*(?:[-*]|\u2022)\s+/;
  var html = document.documentElement;

  // --- Before paint: mark that the script runs (CSS hides the no-JavaScript overview) and apply the saved theme.
  html.setAttribute("data-onrecord-js", "");
  var savedTheme = read(localStore(), THEME_KEY);
  if (savedTheme === "light" || savedTheme === "dark") {
    html.setAttribute("data-theme", savedTheme);
  }

  // --- Hooks for a site's own script, loaded after this one (a deferred script runs in time).
  //   OnRecordChat.on("beforeSend", async (request) => { request.headers["X-Example"] = "..."; });
  //     request = { url, headers, body: { message, conversationId } }. Change it in place; throw to cancel.
  //     The built-in human check has already added its session token header by then.
  //   OnRecordChat.on("afterAnswer", (element, response) => { ... });
  //     element is the answer's message element; response is the parsed POST /chat body (for example, to show sources).
  var hooks = { beforeSend: [], afterAnswer: [] };
  window.OnRecordChat = {
    on: function (name, handler) {
      if (!Object.prototype.hasOwnProperty.call(hooks, name)) {
        throw new Error("OnRecordChat.on: unknown hook '" + name + "'. Use beforeSend or afterAnswer.");
      }
      if (typeof handler !== "function") {
        throw new Error("OnRecordChat.on: the " + name + " handler must be a function.");
      }
      hooks[name].push(handler);
    },
  };

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", start);
  } else {
    start();
  }

  function start() {
    setUpThemeToggles();
    var app = document.querySelector("[data-chat]");
    if (app) {
      setUpChat(app);
    }
  }

  // --- Light and dark ---------------------------------------------------------------------------------------------

  function setUpThemeToggles() {
    var toggles = document.querySelectorAll("[data-theme-toggle]");
    if (!toggles.length) {
      return;
    }

    var media = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;
    var isDark = function () {
      var chosen = html.getAttribute("data-theme");
      return chosen ? chosen === "dark" : !!(media && media.matches);
    };
    var sync = function () {
      toggles.forEach(function (toggle) {
        toggle.setAttribute("aria-pressed", String(isDark()));
      });
    };

    toggles.forEach(function (toggle) {
      toggle.hidden = false;
      toggle.addEventListener("click", function () {
        var next = isDark() ? "light" : "dark";
        html.setAttribute("data-theme", next);
        write(localStore(), THEME_KEY, next);
        sync();
      });
    });
    if (media && media.addEventListener) {
      media.addEventListener("change", sync);
    }
    sync();
  }

  // --- Chat -------------------------------------------------------------------------------------------------------

  function setUpChat(app) {
    var thread = app.querySelector("[data-thread]");
    var composer = app.querySelector("[data-composer]");
    var form = app.querySelector("[data-ask-form]");
    var question = app.querySelector("[data-question]");
    var send = app.querySelector("[data-send]");
    var status = app.querySelector("[data-status]");
    var counter = app.querySelector("[data-counter]");
    var starters = app.querySelector("[data-starters]");
    var newChatButtons = app.querySelectorAll("[data-new-chat]");
    var copyButtons = app.querySelectorAll("[data-copy-chat]");
    if (!thread || !form || !question) {
      return;
    }

    var name = app.getAttribute("data-name") || "this person";
    var chatDays = parseInt(app.getAttribute("data-chat-days") || "7", 10);
    var store = chatDays > 0 ? localStore() : sessionStore();
    var apiBase = app.getAttribute("data-api-base") || "";
    var chatUrl = endpoint(apiBase, "chat");
    var check = humanCheck(apiBase);
    var maxLength = parseInt(question.getAttribute("maxlength") || "0", 10);
    var defaultPlaceholder = question.getAttribute("placeholder") || "";
    var coarsePointer = window.matchMedia && window.matchMedia("(pointer: coarse)").matches;
    var busy = false;
    // Each send gets a number; "New chat" moves it on, so an answer to a cleared chat is dropped when it arrives.
    var generation = 0;
    var inFlight = null;
    var state = load();

    if (composer) {
      composer.hidden = false;
    }

    var restored = null;
    state.messages.forEach(function (message) {
      restored = render(message);
    });
    updateMode();
    updateCounter();
    if (restored) {
      // A returning visitor picks up where they left off: show the latest message.
      scrollTo(restored);
    }

    form.addEventListener("submit", function (event) {
      event.preventDefault();
      ask(question.value);
    });

    question.addEventListener("keydown", function (event) {
      // Enter sends and Shift+Enter adds a line, on keyboards. On touch screens Enter adds a line; the button sends.
      if (event.key === "Enter" && !event.shiftKey && !event.isComposing && !coarsePointer) {
        event.preventDefault();
        ask(question.value);
      }
    });
    question.addEventListener("input", updateCounter);
    // Start the human check while the visitor types, so the first answer isn't kept waiting for it.
    question.addEventListener("focus", function () {
      check.warmUp();
    });

    app.addEventListener("click", function (event) {
      var target = event.target instanceof Element ? event.target : null;
      var chip = target && target.closest("[data-ask], [data-action]");
      if (!chip || !app.contains(chip)) {
        return;
      }

      var action = chip.getAttribute("data-action");
      if (action === "overview") {
        showOverview(label(chip));
      } else if (action === "job-match") {
        question.setAttribute("placeholder", chip.getAttribute("data-placeholder") || defaultPlaceholder);
        question.focus();
      } else if (chip.hasAttribute("data-ask")) {
        ask(chip.getAttribute("data-ask") || label(chip));
      }
    });

    newChatButtons.forEach(function (button) {
      button.addEventListener("click", function () {
        generation++;
        if (inFlight) {
          inFlight.abort();
          inFlight = null;
        }
        setBusy(false);
        state = emptyState();
        remove(store, CHAT_KEY);
        thread.replaceChildren();
        setStatus("");
        question.value = "";
        question.setAttribute("placeholder", defaultPlaceholder);
        updateCounter();
        updateMode();
        question.focus();
      });
    });

    copyButtons.forEach(function (button) {
      button.addEventListener("click", function () {
        var text = transcript();
        if (!navigator.clipboard) {
          setStatus("Copying isn't available in this browser.", "error");
          return;
        }
        navigator.clipboard.writeText(text).then(
          function () { setStatus("Chat copied."); },
          function () { setStatus("The chat couldn't be copied.", "error"); });
      });
    });

    // Sends a question to POST /chat. On any failure the question goes back in the box, so nothing typed is lost.
    async function ask(raw) {
      var text = (raw || "").trim();
      if (busy) {
        return;
      }
      if (!text) {
        question.focus();
        return;
      }
      if (maxLength > 0 && text.length > maxLength) {
        setStatus("Please keep your question under " + maxLength + " characters.", "error");
        return;
      }

      var visitor = { kind: "visitor", text: text };
      state.messages.push(visitor);
      var visitorElement = render(visitor);
      updateMode();
      var typed = question.value;
      question.value = "";
      updateCounter();
      setBusy(true);
      setStatus("Checking " + name + "'s record…");

      var mine = ++generation;
      var controller = typeof AbortController === "function" ? new AbortController() : null;
      inFlight = controller;
      var response = null;
      var body = null;
      var hookError = null;
      var sent = null;
      // Sends once; when the API asks for the human check (401), runs it and sends once more.
      for (var attempt = 0; attempt < 2 && !hookError && mine === generation; attempt++) {
        var request = {
          url: chatUrl,
          headers: { "Content-Type": "application/json" },
          body: { message: text, conversationId: state.conversationId || null },
        };
        try {
          if (attempt > 0) {
            setStatus("Checking this is a person's browser…");
          }
          var token = await check.token(attempt > 0);
          sent = token || null;
          if (token) {
            request.headers[SESSION_HEADER] = token;
          }
          if (attempt > 0) {
            setStatus("Checking " + name + "'s record…");
          }
          for (var i = 0; i < hooks.beforeSend.length; i++) {
            await hooks.beforeSend[i](request);
          }
        } catch (error) {
          hookError = error || new Error("");
          break;
        }
        if (mine !== generation) {
          break;
        }
        try {
          response = await fetch(request.url, {
            method: "POST",
            headers: request.headers,
            body: JSON.stringify(request.body),
            credentials: "omit",
            signal: controller ? controller.signal : undefined,
          });
          body = await response.json().catch(function () { return null; });
        } catch (error) {
          response = null;
        }
        if (!response || response.status !== 401) {
          break;
        }
        check.needed(sent);
      }

      if (mine !== generation) {
        // "New chat" was pressed while this question was out: its answer belongs to a chat that no longer exists.
        return;
      }
      inFlight = null;
      setBusy(false);
      if (response && response.ok && body && typeof body.answer === "string") {
        state.conversationId = body.conversationId || state.conversationId;
        var answer = {
          kind: "answer",
          text: body.answer,
          outcome: typeof body.outcome === "string" ? body.outcome : "Answered",
          suggestions: Array.isArray(body.suggestions) ? body.suggestions.filter(isText) : [],
        };
        state.messages.push(answer);
        save();
        setStatus("");
        question.setAttribute("placeholder", defaultPlaceholder);
        var element = render(answer);
        scrollTo(element);
        hooks.afterAnswer.forEach(function (hook) {
          try { hook(element, body); } catch (error) { console.error(error); }
        });
        return;
      }

      // Take the question back out of the thread and put it back in the box, unless the visitor typed something new.
      state.messages.pop();
      visitorElement.remove();
      updateMode();
      if (!question.value) {
        question.value = typed || text;
        updateCounter();
      }
      var hookMessage = hookError && hookError.message ? String(hookError.message) : "";
      setStatus(hookError ? (hookMessage || "The question wasn't sent.") + " Your question is still in the box." : failureMessage(response, body), "error");
      question.focus();
    }

    function failureMessage(response, body) {
      var fromServer = body && typeof body.answer === "string" && body.answer ? body.answer + " " : "";
      if (!response) {
        return "The chat can't be reached right now. Your question is still in the box; please try again in a few minutes. The overview and full resume still work.";
      }
      if (response.status === 429) {
        return (fromServer || "You've reached the question limit for now. ") + "The overview and full resume still work.";
      }
      if ((response.status === 400 || response.status === 401) && fromServer) {
        return fromServer.trim();
      }
      return (fromServer || "The chat can't answer right now. ") + "Your question is still in the box. The overview and full resume still work.";
    }

    // The overview card is already in the page, built from the knowledge folder, so it needs no chat call.
    function showOverview(chipLabel) {
      if (busy) {
        return;
      }
      if (!overviewCard()) {
        ask(chipLabel);
        return;
      }

      var visitor = { kind: "visitor", text: chipLabel };
      var overview = { kind: "overview" };
      state.messages.push(visitor, overview);
      save();
      render(visitor);
      var element = render(overview);
      updateMode();
      setStatus("");
      scrollTo(element);
    }

    function render(message) {
      var element = document.createElement("div");
      element.setAttribute("data-message", "");
      element.className = "onrecord-message";

      if (message.kind === "visitor") {
        element.setAttribute("data-from", "visitor");
        var heading = hiddenLabel("You said:");
        var text = document.createElement("p");
        text.textContent = message.text;
        element.append(heading, text);
      } else if (message.kind === "overview") {
        element.setAttribute("data-from", "answer");
        element.setAttribute("data-outcome", "Overview");
        var card = overviewCard();
        if (card) {
          element.append(card.cloneNode(true));
        }
        element.append(chipList(startersExcept("overview")));
      } else {
        element.setAttribute("data-from", "answer");
        element.setAttribute("data-outcome", message.outcome || "Answered");
        element.append(hiddenLabel("Answer:"));
        paragraphs(message.text).forEach(function (paragraph) {
          element.append(paragraph);
        });
        if (message.outcome === "SmallTalk") {
          element.append(chipList(startersExcept(null)));
        } else if (message.suggestions && message.suggestions.length) {
          element.append(chipList(message.suggestions.map(function (suggestion) {
            var chip = document.createElement("button");
            chip.type = "button";
            chip.className = "onrecord-chip";
            chip.setAttribute("data-ask", suggestion);
            chip.textContent = suggestion;
            return chip;
          })));
        }
      }

      thread.append(element);
      return element;
    }

    function overviewCard() {
      return app.querySelector("[data-static-overview] [data-overview]");
    }

    // Copies of the page's own starter chips, so a site writes them once.
    function startersExcept(action) {
      if (!starters) {
        return [];
      }
      return Array.prototype.filter
        .call(starters.querySelectorAll("[data-ask], [data-action]"), function (chip) {
          return !action || chip.getAttribute("data-action") !== action;
        })
        .map(function (chip) {
          var copy = chip.cloneNode(true);
          copy.removeAttribute("id");
          return copy;
        });
    }

    function chipList(chips) {
      var list = document.createElement("ul");
      list.className = "onrecord-chips";
      list.setAttribute("data-suggestions", "");
      list.setAttribute("aria-label", "Suggested questions");
      chips.forEach(function (chip) {
        var item = document.createElement("li");
        item.append(chip);
        list.append(item);
      });
      return chips.length ? list : document.createDocumentFragment();
    }

    function updateMode() {
      var inThread = state.messages.length > 0;
      app.setAttribute("data-state", inThread ? "thread" : "landing");
      thread.hidden = !inThread;
      if (starters) {
        // Hiding the chip that has focus would drop keyboard focus to the page, so move it to the ask box first.
        if (inThread && starters.contains(document.activeElement)) {
          question.focus({ preventScroll: true });
        }
        starters.hidden = inThread;
      }
      newChatButtons.forEach(function (button) { button.hidden = !inThread; });
      copyButtons.forEach(function (button) { button.hidden = !inThread; });
    }

    function updateCounter() {
      if (!counter || maxLength <= 0) {
        return;
      }
      var length = question.value.length;
      counter.hidden = length < maxLength * 0.8;
      counter.textContent = length + " of " + maxLength + " characters";
    }

    function setBusy(value) {
      busy = value;
      if (send) {
        send.disabled = value;
      }
      if (value) {
        app.setAttribute("data-busy", "");
      } else {
        app.removeAttribute("data-busy");
      }
    }

    function setStatus(text, kind) {
      if (!status) {
        return;
      }
      status.textContent = text;
      if (kind) {
        status.setAttribute("data-kind", kind);
      } else {
        status.removeAttribute("data-kind");
      }
    }

    function transcript() {
      return state.messages.map(function (message) {
        if (message.kind === "visitor") {
          return "You: " + message.text;
        }
        if (message.kind === "overview") {
          // The card as shown in the thread, so rules scoped to the thread apply too; every copy is the same card.
          var card = (thread && thread.querySelector("[data-overview]")) || overviewCard();
          return "Overview: " + (card ? visibleText(card) : "");
        }
        return "Answer: " + message.text;
      }).join("\n\n");
    }

    function emptyState() {
      return { version: 1, savedAt: Date.now(), conversationId: null, messages: [] };
    }

    function load() {
      var saved = null;
      try {
        saved = JSON.parse(read(store, CHAT_KEY) || "null");
      } catch (error) {
        saved = null;
      }
      var fresh = saved && saved.version === 1 && Array.isArray(saved.messages)
        && (chatDays <= 0 || Date.now() - saved.savedAt < chatDays * DAY_MS);
      if (!fresh) {
        remove(store, CHAT_KEY);
        return emptyState();
      }
      saved.messages = saved.messages.filter(function (message) {
        return message && (message.kind === "overview" || isText(message.text));
      });
      return saved;
    }

    function save() {
      state.savedAt = Date.now();
      write(store, CHAT_KEY, JSON.stringify(state));
    }
  }

  // --- Helpers ----------------------------------------------------------------------------------------------------

  // Joins the API base and a path: "" -> "/chat", "https://api.example.com" -> "https://api.example.com/chat".
  function endpoint(base, path) {
    if (!base) {
      return "/" + path;
    }
    return base.replace(/\/+$/, "") + "/" + path;
  }

  // Answer text as paragraphs and bulleted lists, with web addresses and email addresses as links. Lines that start
  // with "- ", "* " or "\u2022 " (BULLET) become list items. Never parsed as HTML.

  function paragraphs(text) {
    var blocks = [];
    String(text).split(/\n{2,}/).forEach(function (block) {
      var paragraph = null;
      var list = null;
      block.split("\n").forEach(function (line) {
        if (BULLET.test(line)) {
          paragraph = null;
          if (!list) {
            list = document.createElement("ul");
            blocks.push(list);
          }
          var item = document.createElement("li");
          linkify(item, line.replace(BULLET, ""));
          list.append(item);
        } else if (line.trim() !== "") {
          list = null;
          if (paragraph) {
            paragraph.append(document.createElement("br"));
          } else {
            paragraph = document.createElement("p");
            blocks.push(paragraph);
          }
          linkify(paragraph, line);
        }
      });
    });
    return blocks;
  }

  function linkify(parent, line) {
    var pattern = /(https?:\/\/[^\s<>"]+[^\s<>".,;:!?)\]])|([A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,})/g;
    var last = 0;
    var match;
    while ((match = pattern.exec(line)) !== null) {
      parent.append(line.slice(last, match.index));
      var link = document.createElement("a");
      link.href = match[1] ? match[1] : "mailto:" + match[2];
      link.textContent = match[0];
      if (match[1]) {
        link.rel = "noopener noreferrer";
      }
      parent.append(link);
      last = match.index + match[0].length;
    }
    parent.append(line.slice(last));
  }

  function hiddenLabel(text) {
    var span = document.createElement("span");
    span.className = "onrecord-visually-hidden";
    span.textContent = text;
    return span;
  }

  // An element's text without the parts the site's CSS hides (display: none), so copying the overview card gives
  // what visitors see. Works on the source card too: its own container is hidden, but each part's style still applies.
  function visibleText(element) {
    var parts = [];
    (function walk(node) {
      node.childNodes.forEach(function (child) {
        if (child.nodeType === Node.TEXT_NODE) {
          parts.push(child.nodeValue);
        } else if (child.nodeType === Node.ELEMENT_NODE && window.getComputedStyle(child).display !== "none") {
          walk(child);
        }
      });
    })(element);
    return parts.join("").replace(/\s+/g, " ").trim();
  }

  function label(element) {
    return (element.textContent || "").replace(/\s+/g, " ").trim();
  }

  function scrollTo(element) {
    if (element.scrollIntoView) {
      element.scrollIntoView({ block: "start" });
    }
  }

  function isText(value) {
    return typeof value === "string" && value.length > 0;
  }

  // --- Human check -----------------------------------------------------------------------------------------------
  //
  // When the API asks for it (401 from POST /chat), the page gets a small proof-of-work puzzle (ALTCHA format) from
  // the API itself, solves it in a background worker and swaps the answer for a session token, which it keeps for
  // this tab only. Nothing is loaded from anyone else, and no cookie is set. GET /chat/challenge answering 404 means
  // the check is off, and the page stops asking.

  var SESSION_HEADER = "X-OnRecord-Session";
  var SOLVE_TIMEOUT_MS = 30000;

  function humanCheck(apiBase) {
    var challengeUrl = endpoint(apiBase, "chat/challenge");
    var sessionUrl = endpoint(apiBase, "chat/session");
    var tabStore = sessionStore();
    // Kept per API, so two chats on one site that talk to different APIs don't share tokens.
    var api = absolute(endpoint(apiBase, ""));
    var TOKEN_KEY = "onrecord-session:" + api;
    var CHECK_KEY = "onrecord-human-check:" + api;
    var pending = null;

    function saved() {
      try {
        var token = JSON.parse(read(tabStore, TOKEN_KEY) || "null");
        // A margin (a minute, or a quarter of a short token's life), so a token doesn't run out on the way.
        if (!token || typeof token.value !== "string") {
          return null;
        }
        var margin = typeof token.margin === "number" ? token.margin : 60000;
        return token.expiresAt - margin > Date.now() ? token.value : null;
      } catch (error) {
        return null;
      }
    }

    function run() {
      if (!pending) {
        pending = solveOne().finally(function () { pending = null; });
      }
      return pending;
    }

    async function solveOne() {
      var response = await fetch(challengeUrl, { credentials: "omit", cache: "no-store" });
      if (response.status === 404) {
        write(tabStore, CHECK_KEY, "off");
        return null;
      }
      if (!response.ok) {
        throw new Error("The check that this is a person's browser couldn't start. Please try again in a moment.");
      }
      var challenge = await response.json();
      var number = await solve(challenge);
      if (number === null) {
        throw new Error("The check that this is a person's browser didn't finish. Please reload the page and try again.");
      }
      var solution = btoa(JSON.stringify({
        algorithm: challenge.algorithm,
        challenge: challenge.challenge,
        number: number,
        salt: challenge.salt,
        signature: challenge.signature,
      }));
      var session = await fetch(sessionUrl, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ solution: solution }),
        credentials: "omit",
      });
      var body = await session.json().catch(function () { return null; });
      if (!session.ok || !body || typeof body.token !== "string") {
        throw new Error((body && body.answer) || "The check that this is a person's browser didn't pass. Please reload the page and try again.");
      }
      var expiresAt = Date.parse(body.expiresAt);
      write(tabStore, CHECK_KEY, "on");
      write(tabStore, TOKEN_KEY, JSON.stringify({
        value: body.token,
        expiresAt: expiresAt,
        margin: Math.min(60000, Math.max(0, (expiresAt - Date.now()) / 4)),
      }));
      return body.token;
    }

    return {
      // The token to send. Solves a puzzle first when the API is known to want one, or when it has just asked
      // (required). A puzzle already being solved (the warm-up) is waited for rather than solved twice.
      token: async function (required) {
        if (pending) {
          try {
            await pending;
          } catch (error) {
            if (required) {
              throw error;
            }
            // Otherwise POST /chat decides whether the check is needed.
          }
        }
        var token = saved();
        if (token || (!required && read(tabStore, CHECK_KEY) !== "on")) {
          return token;
        }
        return run();
      },
      // The API answered 401 to a request that carried `rejected` (or no token): the check is on, and that token is
      // no good. A newer one, saved by a warm-up that finished meanwhile, is kept.
      needed: function (rejected) {
        write(tabStore, CHECK_KEY, "on");
        var current = saved();
        if (!current || current === rejected) {
          remove(tabStore, TOKEN_KEY);
        }
      },
      // Solves ahead of time, unless the check is known to be off. Errors wait for the real question.
      warmUp: function () {
        if (read(tabStore, CHECK_KEY) !== "off" && !saved()) {
          run().catch(function () { /* tried again when the question is sent */ });
        }
      },
    };
  }

  // Finds n where SHA-256(salt + n) in hex is the challenge. In a worker when the page allows one, so typing stays
  // smooth; on the page itself otherwise. Hashes are checked in batches, which the browser runs side by side.
  // Answers { number } (null when there is none) or { error }.
  function solver(scope) {
    scope.onmessage = async function (event) {
      try {
        var task = event.data;
        var encoder = new TextEncoder();
        var target = task.challenge;
        for (var start = 0; start <= task.maxnumber; start += 500) {
          if (scope.stopped) {
            return;
          }
          var batch = [];
          for (var n = start; n < start + 500 && n <= task.maxnumber; n++) {
            batch.push(crypto.subtle.digest("SHA-256", encoder.encode(task.salt + n)));
          }
          var digests = await Promise.all(batch);
          for (var i = 0; i < digests.length; i++) {
            var bytes = new Uint8Array(digests[i]);
            var hex = "";
            for (var j = 0; j < bytes.length; j++) {
              hex += (bytes[j] < 16 ? "0" : "") + bytes[j].toString(16);
            }
            if (hex === target) {
              scope.postMessage({ number: start + i });
              return;
            }
          }
        }
        scope.postMessage({ number: null });
      } catch (error) {
        scope.postMessage({ error: String((error && error.message) || error) });
      }
    };
  }

  var SOLVER = "(" + solver.toString() + ")(self);";

  // Settles exactly once: with the number, with null, or with an error, and within SOLVE_TIMEOUT_MS. The worker is
  // stopped and its blob: address released either way.
  function solve(challenge) {
    if (!challenge || challenge.algorithm !== "SHA-256" || typeof challenge.salt !== "string"
      || typeof challenge.challenge !== "string" || !Number.isFinite(challenge.maxnumber) || challenge.maxnumber < 0) {
      return Promise.resolve(null);
    }
    if (!window.crypto || !window.crypto.subtle) {
      return Promise.reject(new Error("This page needs a secure (https) connection for the chat."));
    }
    var task = { challenge: challenge.challenge, salt: challenge.salt, maxnumber: challenge.maxnumber };
    return new Promise(function (resolve, reject) {
      var worker = null;
      var url = null;
      var onPage = null;
      var done = false;
      var timer = setTimeout(function () {
        finish(new Error("The check that this is a person's browser took too long. Please try again."));
      }, SOLVE_TIMEOUT_MS);

      function release() {
        if (worker) {
          worker.terminate();
          worker = null;
        }
        if (url) {
          URL.revokeObjectURL(url);
          url = null;
        }
      }

      function finish(error, number) {
        if (done) {
          return;
        }
        done = true;
        clearTimeout(timer);
        release();
        if (onPage) {
          onPage.stopped = true;
        }
        if (error) {
          reject(error);
        } else {
          resolve(number);
        }
      }

      function answer(result) {
        if (result && typeof result.error === "string") {
          finish(new Error("The check that this is a person's browser couldn't run here. Please reload the page and try again."));
        } else {
          finish(null, result && typeof result.number === "number" ? result.number : null);
        }
      }

      // A content policy can block workers from blob: addresses; then the puzzle is solved on the page.
      function solveOnPage() {
        release();
        if (done || onPage) {
          return;
        }
        onPage = { postMessage: answer };
        solver(onPage);
        onPage.onmessage({ data: task });
      }

      try {
        url = URL.createObjectURL(new Blob([SOLVER], { type: "text/javascript" }));
        worker = new Worker(url);
      } catch (error) {
        solveOnPage();
        return;
      }
      worker.onmessage = function (event) {
        answer(event.data);
      };
      worker.onerror = function (event) {
        if (event && event.preventDefault) {
          event.preventDefault();
        }
        solveOnPage();
      };
      worker.postMessage(task);
    });
  }

  function absolute(url) {
    try {
      return new URL(url, window.location.href).href;
    } catch (error) {
      return url;
    }
  }

  // Storage can be blocked (private modes, strict settings); the chat then simply isn't kept.
  function localStore() {
    try { return window.localStorage; } catch (error) { return null; }
  }

  function sessionStore() {
    try { return window.sessionStorage; } catch (error) { return null; }
  }

  function read(store, key) {
    try { return store ? store.getItem(key) : null; } catch (error) { return null; }
  }

  function write(store, key, value) {
    try { if (store) { store.setItem(key, value); } } catch (error) { /* full or blocked: not kept */ }
  }

  function remove(store, key) {
    try { if (store) { store.removeItem(key); } } catch (error) { /* blocked */ }
  }
})();
