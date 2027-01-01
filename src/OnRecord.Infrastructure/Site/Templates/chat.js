// OnRecord reference chat front end. Design: docs/web-front-end.md; hooks and settings: docs/chat-front-end.md.
//
// Behaviour only. It finds elements by data- attributes, never by class, tag order or position, and never sets
// styles: it toggles `hidden`, `disabled` and data- attributes that the stylesheet keys off. The one movement a
// stylesheet can't express, the ask box gliding to its new place, is in glide(). Load it without `defer`
// in <head>, so the saved light or dark theme is applied before the page paints; the rest waits for the page.
(function () {
  "use strict";

  var THEME_KEY = "onrecord-theme";
  var CHAT_KEY = "onrecord-chat";
  var DAY_MS = 24 * 60 * 60 * 1000;
  // Answer Markdown (see paragraphs()) and language tag check. Set here, before start() can run and restore a saved chat.
  var BULLET = /^\s*(?:[-*]|\u2022)\s+/;
  var NUMBERED = /^\s*(\d{1,3})[.)]\s+/;
  var HEADING = /^\s{0,3}(#{1,6})\s+(.+)$/;
  var LANGUAGE_TAG = /^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$/;
  // Groups: 1 `code`, 2 **bold**, 3 *italic*, 4 and 5 [text](address), 6 a bare web address, 7 an email address.
  var INLINE = new RegExp([
    "`([^`]+)`",
    "\\*\\*([^\\s*](?:.*?[^\\s*])?)\\*\\*",
    "\\*([^\\s*](?:[^*]*?[^\\s*])?)\\*",
    // The address may hold balanced parentheses, as in https://example.com/Project_(software).
    "\\[([^\\]]+)\\]\\(((?:https?:\\/\\/|mailto:)(?:[^\\s()]|\\([^\\s()]*\\))+)\\)",
    "(https?:\\/\\/[^\\s<>\"]+[^\\s<>\".,;:!?)\\]])",
    "([A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,})",
  ].join("|"), "g");
  var html = document.documentElement;
  var started = false;
  var themeToggles = []; // Those set up so far.

  // --- Before paint: mark that the script runs (CSS hides the no-JavaScript overview) and apply the saved theme.
  html.setAttribute("data-onrecord-js", "");
  var savedTheme = read(localStore(), THEME_KEY);
  if (savedTheme === "light" || savedTheme === "dark") {
    html.setAttribute("data-theme", savedTheme);
  }

  // --- Hooks for a site's own script, loaded after this one (a deferred script runs in time).
  //   OnRecordChat.on("beforeSend", async (request) => { request.headers["X-Example"] = "..."; });
  //     request = { url, headers, body: { message, conversationId, source? } }. Change it in place; throw to cancel.
  //     A pasted job posting goes to another url, with posting in the place of message.
  //     source is the page address's ?from= tag, on a chat's first question only.
  //     The built-in human check has already added its session token header by then.
  //   OnRecordChat.on("afterAnswer", (element, response) => { ... });
  //     element is the answer's message element; response is the parsed POST /chat body (for example, to show sources), or
  //     the POST /match one when it shows what is on record for a job posting.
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

  // Settles once the page's deferred scripts have run, and any DOMContentLoaded handlers of theirs. start() can run
  // before that, so a question waits for this before the beforeSend hooks: a site's own script may still add one.
  var pageReady = Promise.resolve();
  if (document.readyState === "loading") {
    pageReady = new Promise(function (resolve) {
      document.addEventListener("DOMContentLoaded", function () { setTimeout(resolve, 0); });
    });
    document.addEventListener("DOMContentLoaded", start);
    // The browser can paint before DOMContentLoaded. Starting just before that first paint keeps the landing page from
    // showing for a moment before a saved chat, most visibly while one page fades into another.
    window.addEventListener("pagereveal", function () {
      // In time for the picture the browser takes of the top bar. start() picks up any toggle that hasn't arrived yet.
      setUpThemeToggles();
      var app = document.querySelector("[data-chat]");
      // Something after the chat means all of it has arrived; otherwise leave it to DOMContentLoaded.
      if (app && app.nextSibling) {
        start();
      }
    });
  } else {
    start();
  }

  function start() {
    setUpThemeToggles();
    if (started) {
      return;
    }
    started = true;
    setUpSiteMenu();
    setUpConnect();
    var app = document.querySelector("[data-chat]");
    if (app) {
      setUpChat(app);
    }
  }

  // --- Light and dark ---------------------------------------------------------------------------------------------

  // Sets up the toggles on the page that aren't yet, so it can run again once more of the page has arrived.
  function setUpThemeToggles() {
    var added = Array.prototype.filter.call(document.querySelectorAll("[data-theme-toggle]"), function (toggle) {
      return themeToggles.indexOf(toggle) === -1;
    });
    if (!added.length) {
      return;
    }
    var first = !themeToggles.length;
    themeToggles = themeToggles.concat(added);

    var media = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;
    var systemDark = function () {
      return !!(media && media.matches);
    };
    var isDark = function () {
      var chosen = html.getAttribute("data-theme");
      return chosen ? chosen === "dark" : systemDark();
    };
    var sync = function () {
      themeToggles.forEach(function (toggle) {
        toggle.setAttribute("aria-pressed", String(isDark()));
      });
    };

    added.forEach(function (toggle) {
      toggle.hidden = false;
      toggle.addEventListener("click", function () {
        var next = isDark() ? "light" : "dark";
        if ((next === "dark") === systemDark()) {
          html.removeAttribute("data-theme");
          remove(localStore(), THEME_KEY);
        } else {
          html.setAttribute("data-theme", next);
          write(localStore(), THEME_KEY, next);
        }
        sync();
      });
    });
    sync();
    if (!first) {
      return;
    }
    if (media && media.addEventListener) {
      media.addEventListener("change", sync);
    }
    window.addEventListener("storage", function (event) {
      if (event.storageArea !== localStore() || (event.key !== null && event.key !== THEME_KEY)) {
        return;
      }
      var next = event.newValue;
      if (next === "light" || next === "dark") {
        html.setAttribute("data-theme", next);
      } else {
        html.removeAttribute("data-theme");
      }
      sync();
    });
  }

  // --- Site menu --------------------------------------------------------------------------------------------------

  // The browser opens and closes the menu (a popover). This only closes it when a link in it is followed, so it isn't
  // still open on coming back, and when the window grows wide enough to show the links as a row.
  function setUpSiteMenu() {
    document.querySelectorAll("[data-site-menu]").forEach(function (menu) {
      if (!menu.hidePopover) {
        return;
      }
      menu.addEventListener("click", function (event) {
        if (event.target instanceof Element && event.target.closest("a")) {
          menu.hidePopover();
        }
      });
      window.addEventListener("resize", function () {
        var button = document.querySelector("[popovertarget='" + menu.id + "']");
        if (button && !button.getClientRects().length) {
          menu.hidePopover();
        }
      });
    });
  }

  // --- Connect via MCP --------------------------------------------------------------------------------------------

  // The browser opens and closes the guide (a dialog). This opens it in browsers that don't know a button's command
  // yet, and shows the Copy buttons where copying is possible.
  function setUpConnect() {
    if (!("commandForElement" in HTMLButtonElement.prototype)) {
      document.querySelectorAll("[data-connect-open]").forEach(function (button) {
        button.addEventListener("click", function () {
          var dialog = document.getElementById(button.getAttribute("commandfor"));
          if (dialog && dialog.showModal && !dialog.open) {
            dialog.showModal();
          }
        });
      });
    }
    if (!navigator.clipboard) {
      return;
    }
    document.querySelectorAll("[data-copy]").forEach(function (block) {
      var text = block.querySelector("[data-copy-text]");
      var button = block.querySelector("[data-copy-button]");
      var status = block.querySelector("[data-copy-status]");
      if (!text || !button) {
        return;
      }
      var report = function (message) {
        if (status) {
          status.textContent = message;
        }
      };
      button.hidden = false;
      button.addEventListener("click", function () {
        // Emptied first, so copying again is announced again.
        report("");
        navigator.clipboard.writeText(text.textContent).then(
          function () { report("Copied."); },
          function () { report("Couldn't copy. Select the text instead."); });
      });
    });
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
    var jobForm = app.querySelector("[data-job-form]");
    var pasteBox = app.querySelector("[data-posting]");
    var postingCounter = app.querySelector("[data-posting-counter]");
    var matchButton = app.querySelector("[data-match-posting]");
    var draftButton = app.querySelector("[data-draft]");
    if (!thread || !form || !question) {
      return;
    }

    // Screen readers hear each new answer from one hidden line whose text is replaced, not from the thread. A thread
    // marked role="log" (as in older templates) is a live region too, and some readers, such as Narrator, read an
    // earlier message again when it grows; aria-live="off" stops that, and the thread is still read as a list of
    // messages when the visitor moves through it.
    thread.setAttribute("aria-live", "off");
    var announcer = document.createElement("div");
    announcer.className = "onrecord-visually-hidden";
    announcer.setAttribute("data-announcer", "");
    announcer.setAttribute("aria-live", "polite");
    announcer.setAttribute("aria-atomic", "true");
    // Inside the thread's container (the page's main area), so the line isn't stray text outside every landmark.
    thread.parentNode.append(announcer);
    var announceTimer = null;

    var name = app.getAttribute("data-name") || "this person";
    var chatDays = parseInt(app.getAttribute("data-chat-days") || "7", 10);
    var store = chatDays > 0 ? localStore() : sessionStore();
    var apiBase = app.getAttribute("data-api-base") || "";
    var resumeUrl = pageUrl(app.getAttribute("data-resume-url") || "resume/");
    var chatUrl = endpoint(apiBase, "chat");
    var matchUrl = endpoint(apiBase, "match");
    // Where the visit came from, as the link put it (?from=newsletter). Read once; sent only with the first question
    // of a chat, and the API keeps it only when it is one of the owner's Chat:SourceTags.
    var source = linkSource();
    var check = humanCheck(apiBase);
    var maxLength = parseInt(question.getAttribute("maxlength") || "0", 10);
    var maxPosting = parseInt((pasteBox && pasteBox.getAttribute("data-max-length")) || "0", 10);
    // Null when the page has no paste box, or no wording for a result, as in a site's own index.html from before there was one.
    var jobMatch = jobForm && pasteBox ? jobMatchParts(app, resumeUrl, maxLength) : null;
    // The page can say one thing when AI looks for related work, and another when it doesn't.
    app.querySelectorAll("[data-related-work]").forEach(function (part) {
      if (part.getAttribute("data-related-work") !== (app.getAttribute("data-related-work") || "off")) {
        part.remove();
      }
    });
    var defaultPlaceholder = question.getAttribute("placeholder") || "";
    var coarsePointer = window.matchMedia && window.matchMedia("(pointer: coarse)").matches;
    var busy = false;
    // Each send gets a number; "New chat" moves it on, so an answer to a cleared chat is dropped when it arrives, and
    // so is word of a copy that finishes late.
    var generation = 0;
    var inFlight = null;
    // The waiting message, in the place the answer will take.
    var pending = null;
    // Whether the paste box is in the ask box's place, what had the focus and where the page was before that, and whether its text is
    // over the limit.
    var pasting = false;
    var cameFrom = null;
    var tooLong = false;
    // Postings that had no place in the paste box because another one was there, the latest last. The box takes them back once it is empty.
    var kept = [];
    // Whether the status says that a few words had no room in the ask box.
    var noRoom = false;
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
      // A returning visitor picks up where they left off: show the latest message, at once.
      scrollTo(restored, false);
    }

    form.addEventListener("submit", function (event) {
      event.preventDefault();
      ask();
    });

    question.addEventListener("keydown", function (event) {
      // Enter sends and Shift+Enter adds a line, on keyboards. On touch screens Enter adds a line; the button sends.
      if (event.key === "Enter" && !event.shiftKey && !event.isComposing && event.keyCode !== 229 && !coarsePointer) {
        event.preventDefault();
        ask();
      }
    });
    question.addEventListener("input", function () {
      updateCounter();
      if (noRoom) {
        noRoom = false;
        clearStatus();
      }
    });
    // Start the human check while the visitor types, so the first answer isn't kept waiting for it.
    question.addEventListener("focus", function () {
      check.warmUp();
    });

    if (jobMatch) {
      jobForm.addEventListener("submit", function (event) {
        event.preventDefault();
        matchPosting();
      });
      pasteBox.addEventListener("input", function () {
        var was = tooLong;
        updatePosting();
        if (tooLong !== was) {
          sayTooLong();
          offerKeptPosting();
        }
      });
      pasteBox.addEventListener("focus", function () {
        check.warmUp();
      });
      // Text mostly comes in by "paste". "beforeinput" is for text that is dropped, or put in by a phone keyboard's own clipboard.
      question.addEventListener("paste", takeLongText);
      question.addEventListener("beforeinput", takeLongText);
    }

    app.addEventListener("click", function (event) {
      var target = event.target instanceof Element ? event.target : null;
      var chip = target && target.closest("[data-ask], [data-action]");
      if (!chip || !app.contains(chip)) {
        return;
      }

      var action = chip.getAttribute("data-action");
      if (action === "overview") {
        showOverview(label(chip));
      } else if (action === "job-match" && jobMatch) {
        openPasteBox({ from: chip });
      } else if (action === "job-match") {
        question.setAttribute("placeholder", chip.getAttribute("data-placeholder") || defaultPlaceholder);
        question.focus();
      } else if (action === "chat") {
        closePasteBox();
      } else if (chip.hasAttribute("data-ask")) {
        ask(questionOf(chip));
      }
    });

    newChatButtons.forEach(function (button) {
      button.addEventListener("click", function () {
        var cleared = clearedChat();
        generation++;
        pending = null;
        if (inFlight) {
          inFlight.abort();
          inFlight = null;
        }
        setBusy(false);
        state = emptyState();
        remove(store, CHAT_KEY);
        moveComposer(function () {
          thread.replaceChildren();
          clearAnnouncement();
          setStatus("");
          question.value = "";
          question.setAttribute("placeholder", defaultPlaceholder);
          updateCounter();
          if (pasteBox) {
            pasteBox.value = "";
            kept = [];
            updatePosting();
          }
          showPasteBox(false);
          updateMode();
          if (!coarsePointer) {
            question.focus();
          }
        });
        offerUndo(cleared);
      });
    });

    copyButtons.forEach(function (button) {
      button.addEventListener("click", function () {
        var text = transcript();
        if (!navigator.clipboard) {
          setStatus("Copying isn't available in this browser.", "error");
          return;
        }
        // Copying can take a while (the browser may ask first). By then the status line may belong to a newer
        // question, or offer to undo New chat, so say nothing over it.
        var mine = generation;
        var report = function (message, kind) {
          if (mine === generation) {
            setStatus(message, kind);
          }
        };
        navigator.clipboard.writeText(text).then(
          function () { report("Chat copied."); },
          function () { report("The chat couldn't be copied.", "error"); });
      });
    });

    // What "Undo" brings back after "New chat": the turns that were complete, and what was in the ask box and the paste box. A
    // question or posting still waiting for its answer goes back in its box instead, as it does when sending fails.
    function clearedChat() {
      var messages = state.messages.slice();
      var unanswered = busy ? messages.pop() : null;
      var waiting = function (isPosting) {
        return unanswered && !!unanswered.posting === isPosting ? unanswered.text : "";
      };
      return {
        state: { version: state.version, savedAt: state.savedAt, conversationId: state.conversationId, messages: messages },
        question: question.value || waiting(false),
        postings: kept.concat(waiting(true), pasteBox ? pasteBox.value : "").filter(isText),
        pasting: pasting || !!waiting(true),
      };
    }

    // Says the chat was cleared, with a button to bring it back. The next status text, such as a new question's,
    // takes its place, and the cleared chat goes with it.
    function offerUndo(cleared) {
      if (!status) {
        return;
      }
      setStatus("Chat cleared. ");
      var undo = document.createElement("button");
      undo.type = "button";
      undo.className = "onrecord-text-button";
      undo.setAttribute("data-undo", "");
      undo.textContent = "Undo";
      undo.addEventListener("click", function () {
        state = cleared.state;
        var last = null;
        moveComposer(function () {
          state.messages.forEach(function (message) { last = render(message); });
          if (!question.value) {
            question.value = cleared.question;
          }
          updateCounter();
          if (pasteBox) {
            kept = cleared.postings.concat(kept);
            takeKeptPosting();
          }
          updateMode();
          showPasteBox(pasting || cleared.pasting);
          setStatus("Chat restored.");
          if (pasting) {
            if (tooLong) {
              sayTooLong();
            }
            offerKeptPosting();
          }
        });
        if (last) {
          // Not save(): that would start the days the chat is kept again.
          write(store, CHAT_KEY, JSON.stringify(state));
          scrollTo(last, false);
        }
        if (pasting) {
          // "Back to chat" then leads to the latest message.
          cameFrom.scroll = window.scrollY;
          scrollTo(jobForm, false);
        }
        if (coarsePointer && last) {
          focusThread();
        } else {
          (pasting ? pasteBox : question).focus({ preventScroll: true });
        }
      });
      status.append(undo);
      if (coarsePointer) {
        // The button that was pressed is hidden now, and focusing the ask box would open the on-screen keyboard over
        // this one.
        undo.focus({ preventScroll: true });
      }
    }

    // Sends a question to POST /chat: a chip's, or without one what is in the ask box. A chip leaves what is typed there alone.
    async function ask(chosen) {
      var typed = question.value;
      var text = (chosen || typed).trim();
      if (busy) {
        return;
      }
      if (!text) {
        question.focus();
        return;
      }
      if (maxLength > 0 && text.length > maxLength) {
        sayTooLongToAsk();
        return;
      }

      await take({
        name: "question",
        message: { kind: "visitor", text: text },
        url: chatUrl,
        body: { message: text },
        clear: function () {
          if (!chosen) {
            question.value = "";
            updateCounter();
          }
        },
        putBack: function () {
          showPasteBox(false);
          var hasOther = question.value.trim() && question.value.trim() !== text;
          if (!hasOther) {
            question.value = chosen || typed;
            updateCounter();
          }
          question.focus();
          return hasOther ? function () { swapQuestion(text); } : null;
        },
        read: function (body) {
          if (typeof body.answer !== "string") {
            return null;
          }
          var language = validLanguage(body.language);
          var reply = {
            kind: "answer",
            text: body.answer,
            outcome: typeof body.outcome === "string" ? body.outcome : "Answered",
            suggestions: Array.isArray(body.suggestions) ? body.suggestions.filter(isText) : [],
            sources: validSources(body.sources),
          };
          if (language) {
            reply.language = language;
          }
          return reply;
        },
      });
    }

    // Sends the text in the paste box to POST /match.
    async function matchPosting() {
      var text = pasteBox.value.trim();
      if (busy || tooLong) {
        return;
      }
      if (!text) {
        pasteBox.focus();
        return;
      }

      await take({
        name: "posting",
        message: { kind: "visitor", text: text, posting: true },
        url: matchUrl,
        body: { posting: text },
        clear: function () {
          pasteBox.value = "";
          updatePosting();
        },
        putBack: function () {
          var hasOther = pasteBox.value.trim() && pasteBox.value.trim() !== text;
          if (hasOther) {
            // The visitor may be typing in it.
            kept.push(text);
          }
          openPasteBox(hasOther ? {} : { text: text });
          return hasOther ? swapPosting : null;
        },
        read: function (body) {
          return body.outcome === "Matched" ? validMatch(body) : null;
        },
      });
    }

    // One turn: shows the visitor's message and the wait, sends the request, and shows the reply in the wait's place. On any failure,
    // or when turn.read() finds no reply in the answer, what was sent goes back in its box, so nothing typed is lost.
    async function take(turn) {
      clearAnnouncement();
      state.messages.push(turn.message);
      var visitorElement = null;
      var waiting = "Checking " + name + "'s record…";
      moveComposer(function () {
        visitorElement = render(turn.message);
        pending = renderPending(waiting);
        updateMode();
        showPasteBox(false);
        turn.clear();
        setBusy(true);
        setStatus(waiting, "waiting");
        if (coarsePointer && document.activeElement === question) {
          // Closes the on-screen keyboard, so the answer has the whole screen.
          focusThread();
        }
        showTurn(visitorElement, pending);
      });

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
          url: turn.url,
          headers: { "Content-Type": "application/json" },
          body: Object.assign({}, turn.body, { conversationId: state.conversationId || null }),
        };
        if (!state.conversationId && source) {
          request.body.source = source;
        }
        try {
          // The waiting cue is set once, before the loop: a second status line would be announced again.
          var token = await check.token(attempt > 0);
          await pageReady;
          if (mine !== generation) {
            return;
          }
          sent = token || null;
          if (token) {
            request.headers[SESSION_HEADER] = token;
          }
          for (var i = 0; i < hooks.beforeSend.length; i++) {
            await hooks.beforeSend[i](request);
            if (mine !== generation) {
              return;
            }
          }
        } catch (error) {
          hookError = error || new Error("");
          break;
        }
        try {
          response = await fetch(request.url, {
            method: "POST",
            headers: request.headers,
            body: JSON.stringify(request.body),
            credentials: "omit",
            // The page address can carry more than the tag (?from=...&anything); none of it goes to the API.
            referrerPolicy: "no-referrer",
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
        // "New chat" was pressed while this was out: its reply belongs to a chat that no longer exists.
        return;
      }
      inFlight = null;
      setBusy(false);
      pending.remove();
      pending = null;
      var ok = !!(response && response.ok && body);
      if (ok) {
        // Also when there is nothing to show: the API has started the chat, or gone on with it.
        state.conversationId = body.conversationId || state.conversationId;
      }
      var reply = ok ? turn.read(body) : null;
      if (reply) {
        state.messages.push(reply);
        save();
        setStatus("");
        question.setAttribute("placeholder", defaultPlaceholder);
        // The answer takes the waiting message's place, and the page stays where the visitor has it.
        var element = render(reply);
        markLatest(element);
        element.setAttribute("data-new", "");
        announce("Answer: ", reply.kind === "match" ? jobMatch.spoken(element) : plainText(reply.text), reply.kind === "match" ? null : reply.language);
        hooks.afterAnswer.forEach(function (hook) {
          try { hook(element, body); } catch (error) { console.error(error); }
        });
        return;
      }

      // Take the message back out of the thread. What was sent goes back in its box, unless the visitor typed something new there.
      state.messages.pop();
      visitorElement.remove();
      updateMode();
      var swap = turn.putBack();
      var hookMessage = hookError && hookError.message ? String(hookError.message) : "";
      setStatus(hookError ? (hookMessage || "The " + turn.name + " wasn't sent.") + (swap ? "" : " Your " + turn.name + " is still in the box.")
        : failureMessage(response, body, turn.name, !swap), "error");
      if (swap) {
        offerSwap("There is other text in the box, and the " + turn.name + " you sent is kept too.", swap);
      }
    }

    function failureMessage(response, body, what, inBox) {
      var fromServer = body && typeof body.answer === "string" && body.answer ? body.answer + " " : "";
      if (!response) {
        return "The chat can't be reached right now. " + (inBox ? "Your " + what + " is still in the box; please" : "Please")
          + " try again in a few minutes. The overview and full resume still work.";
      }
      if (response.status === 429) {
        return (fromServer || "You've reached the " + what + " limit for now. ") + "The overview and full resume still work.";
      }
      if ((response.ok || response.status === 400 || response.status === 401) && fromServer) {
        return fromServer.trim();
      }
      return (fromServer || "The chat can't answer right now. ") + (inBox ? "Your " + what + " is still in the box. " : "")
        + "The overview and full resume still work.";
    }

    // Adds to the status line that a text is kept, which had no place in a box because of what else is there, and a button that swaps them.
    function offerSwap(words, swap) {
      if (!status) {
        return;
      }
      var button = document.createElement("button");
      button.type = "button";
      button.className = "onrecord-text-button";
      button.setAttribute("data-swap", "");
      button.textContent = "Swap them";
      button.addEventListener("click", function () {
        setStatus("");
        swap();
      });
      status.append((status.textContent ? " " : "") + words + " ", button);
    }

    function swapQuestion(other) {
      var text = question.value;
      showPasteBox(false);
      question.value = other;
      updateCounter();
      question.focus();
      offerSwap("Your other question is kept too.", function () { swapQuestion(text); });
    }

    function swapPosting() {
      openPasteBox({ text: kept.pop() });
    }

    function offerKeptPosting() {
      if (kept.length && pasteBox.value.trim()) {
        offerSwap("Your other posting is kept too.", swapPosting);
      }
    }

    // Swaps the ask box for the paste box, or back. What is in each stays there. from is what the focus goes back to afterwards.
    function showPasteBox(open, from) {
      if (open === pasting) {
        return;
      }
      var hadFocus = !open && jobForm.contains(document.activeElement);
      if (open) {
        cameFrom = { element: from || question, scroll: window.scrollY };
      }
      pasting = open;
      app.toggleAttribute("data-job", open);
      app.querySelectorAll("[data-when]").forEach(function (part) {
        part.hidden = (part.getAttribute("data-when") === "job") !== open;
      });
      updateMode();
      updatePosting();
      if (hadFocus) {
        focusAskBox();
      }
    }

    // Opens the paste box. options = { text, why, from }, all optional: text to put in it, and why when it opens by itself.
    function openPasteBox(options) {
      showPasteBox(true, options.from);
      if (options.text) {
        if (pasteBox.value.trim() && pasteBox.value.trim() !== options.text.trim()) {
          kept.push(pasteBox.value);
        }
        pasteBox.value = options.text;
      }
      takeKeptPosting();
      if (tooLong) {
        sayTooLong();
      } else if (options.why) {
        setStatus(options.why);
      } else {
        clearStatus();
      }
      offerKeptPosting();
      scrollTo(jobForm, motionTime(app) > 0);
      pasteBox.focus({ preventScroll: true });
      if (options.text) {
        // The start of the posting is what the visitor will recognise.
        pasteBox.setSelectionRange(0, 0);
        pasteBox.scrollTop = 0;
      }
    }

    function takeKeptPosting() {
      if (kept.length && !pasteBox.value.trim()) {
        pasteBox.value = kept.pop();
      }
      updatePosting();
    }

    // "Back to chat": the page and the focus go back to where they were.
    function closePasteBox() {
      if (!pasting) {
        return;
      }
      showPasteBox(false);
      clearStatus();
      window.scrollTo({ top: cameFrom.scroll, behavior: "auto" });
      var element = cameFrom.element;
      (element.isConnected && element.getClientRects().length ? element : question).focus({ preventScroll: true });
    }

    // The ask box would cut what it has no room for without a word. So the paste box takes a posting, or a part of one, whole, and a few
    // words stay out with a line that says why. A single character is typed: there the browser stops at the limit, and the counter shows it.
    // Text that a keyboard is still putting together, or corrects, takes the place of some that is there, but an event doesn't say how much.
    function takeLongText(event) {
      var data = event.clipboardData || event.dataTransfer;
      var text = (data ? data.getData("text/plain") : event.data || "").replace(/\r\n?/g, "\n").trimEnd();
      if (maxLength <= 0 || event.isComposing || event.inputType === "insertReplacementText" || Array.from(text).length < 2
        || lengthWith(text, event) <= maxLength) {
        return;
      }

      event.preventDefault();
      text = text.trim();
      if (text.length > 200 || text.indexOf("\n") >= 0) {
        openPasteBox({ text: text, why: "That was too long for a chat question, so it's ready to match as a job posting." });
      } else {
        noRoom = true;
        sayTooLongToAsk();
      }
    }

    // How long the question gets with a text put in. The text takes the place of what is selected, unless it is dropped beside it. When the
    // selection itself is moved, the browser has already taken it out.
    function lengthWith(text, event) {
      var selected = event.inputType === "insertFromDrop" ? 0 : question.selectionEnd - question.selectionStart;
      return question.value.length - selected + text.length;
    }

    function sayTooLongToAsk() {
      setStatus("Please keep your question under " + maxLength + " characters.", "error");
    }

    // Counts what is in the paste box. Over the limit nothing is cut: the counter says by how much, and the button waits.
    function updatePosting() {
      var length = pasteBox.value.trim().length;
      tooLong = maxPosting > 0 && length > maxPosting;
      if (postingCounter) {
        postingCounter.textContent = count(length) + (maxPosting > 0 ? " of " + count(maxPosting) : "") + " characters"
          + (tooLong ? ", " + count(length - maxPosting) + " too many" : "");
        postingCounter.toggleAttribute("data-over", tooLong);
      }
      if (matchButton) {
        matchButton.disabled = busy || tooLong;
      }
      // The way back to a posting that isn't sent yet. The chat may have no other button for it.
      if (draftButton) {
        draftButton.hidden = !length && !kept.length;
      }
    }

    function sayTooLong() {
      setStatus(tooLong ? "That's over " + count(maxPosting) + " characters. Try pasting just the list of what they're looking for." : "",
        tooLong ? "error" : "");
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
      moveComposer(function () {
        var visitorElement = render(visitor);
        var element = render(overview);
        updateMode();
        showPasteBox(false);
        setStatus("");
        showTurn(visitorElement, element);
        var card = element.querySelector("[data-overview]");
        if (card) {
          announce("Overview: ", visibleText(card));
        }
      });
    }

    // Shows a new question and what follows it (the waiting message or the overview card): the question goes to the
    // top of the window, under the top bar, or the reply does when the question leaves no room for it above the ask box, which covers the
    // bottom of the window.
    function showTurn(visitorElement, reply) {
      markLatest(reply);
      // The stylesheet's scroll padding is the height of a top bar that stays in view, when there is one.
      var bar = parseFloat(window.getComputedStyle(html).scrollPaddingTop) || 0;
      var room = window.innerHeight - bar - (composer ? composer.getBoundingClientRect().height : 0);
      // How far the reply's first lines reach below the question's top, with the gap kept above the question.
      var needed = reply.getBoundingClientRect().top - visitorElement.getBoundingClientRect().top + 64;
      scrollTo(needed > room ? reply : visitorElement, motionTime(app) > 0);
      // Marked after scrolling, so the entrance's movement doesn't shift where the scroll ends.
      visitorElement.setAttribute("data-new", "");
      reply.setAttribute("data-new", "");
    }

    // The stylesheet reserves space under the latest reply, so the question above it can reach the top of the window
    // and a short answer doesn't move the page. Restored chats have none.
    function markLatest(element) {
      thread.querySelectorAll("[data-latest]").forEach(function (previous) {
        previous.removeAttribute("data-latest");
      });
      element.setAttribute("data-latest", "");
    }

    // Hidden from screen readers: the status line already announces the wait. Not a message, so it is never saved,
    // copied or counted.
    function renderPending(text) {
      var element = document.createElement("div");
      element.className = "onrecord-pending";
      element.setAttribute("data-pending", "");
      element.setAttribute("aria-hidden", "true");
      var dots = document.createElement("span");
      dots.className = "onrecord-dots";
      dots.append(document.createElement("span"), document.createElement("span"), document.createElement("span"));
      var words = document.createElement("span");
      words.textContent = text;
      element.append(dots, words);
      thread.append(element);
      return element;
    }

    function render(message) {
      var element = document.createElement("div");
      element.setAttribute("data-message", "");
      element.className = "onrecord-message";

      if (message.kind === "visitor" && message.posting && jobMatch) {
        element.setAttribute("data-from", "visitor");
        element.append(hiddenLabel("You said:"), jobMatch.posting(message.text));
      } else if (message.kind === "visitor") {
        element.setAttribute("data-from", "visitor");
        var heading = hiddenLabel("You said:");
        var text = document.createElement("p");
        text.textContent = message.text;
        element.append(heading, text);
      } else if (message.kind === "match") {
        element.setAttribute("data-from", "answer");
        element.setAttribute("data-outcome", "Matched");
        element.append(hiddenLabel("Answer:"), jobMatch.result(message));
      } else if (message.kind === "overview") {
        element.setAttribute("data-from", "answer");
        element.setAttribute("data-outcome", "Overview");
        var card = overviewCard();
        if (card) {
          element.append(card.cloneNode(true));
        }
        element.append(chipList(startersExcept("overview")));
      } else {
        var answerLang = validLanguage(message.language);
        element.setAttribute("data-from", "answer");
        element.setAttribute("data-outcome", message.outcome || "Answered");
        element.append(hiddenLabel("Answer:"));
        paragraphs(message.text).forEach(function (paragraph) {
          applyLanguage(paragraph, answerLang);
          element.append(paragraph);
        });
        element.append(sourceList(message.sources));
        if (message.outcome === "SmallTalk") {
          element.append(chipList(startersExcept(null)));
        } else if (message.suggestions && message.suggestions.length) {
          element.append(chipList(message.suggestions.map(function (suggestion) {
            var chip = document.createElement("button");
            chip.type = "button";
            chip.className = "onrecord-chip";
            chip.setAttribute("data-ask", suggestion);
            chip.textContent = suggestion;
            applyLanguage(chip, answerLang);
            return chip;
          })));
        }
      }

      thread.append(element);
      return element;
    }

    // The resume sections an answer came from, as links. Only roles and projects become sources, and both have a
    // section on the resume page, so every link lands somewhere.
    function sourceList(sources) {
      sources = validSources(sources);
      if (!sources.length) {
        return document.createDocumentFragment();
      }
      var list = document.createElement("ul");
      list.className = "onrecord-sources";
      list.setAttribute("data-sources", "");
      list.setAttribute("aria-label", "Sources on the resume");
      sources.forEach(function (source) {
        var item = document.createElement("li");
        var link = document.createElement("a");
        link.className = "onrecord-source";
        link.textContent = source.title;
        linkToSource(link, source, resumeUrl);
        item.append(link);
        list.append(item);
      });
      return list;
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
        // Hiding the chip that has focus would drop keyboard focus to the page, so move it first.
        if (inThread && starters.contains(document.activeElement)) {
          focusAskBox();
        }
        starters.hidden = inThread || pasting;
      }
      newChatButtons.forEach(function (button) { button.hidden = !inThread; });
      copyButtons.forEach(function (button) { button.hidden = !inThread; });
    }

    // Makes a change to the page. When it starts or clears a chat, the ask box glides to its new place; within a chat
    // it stays put, even when it shrinks back after a long question.
    function moveComposer(change) {
      var before = app.getAttribute("data-state");
      glide(composer, change, function () { return app.getAttribute("data-state") !== before; });
    }

    // Empties the line first and fills it a moment later, so the same words twice are still read twice.
    function announce(prefix, text, language) {
      clearAnnouncement();
      announceTimer = setTimeout(function () {
        var lang = validLanguage(language);
        if (lang && !samePageLanguage(lang)) {
          var body = document.createElement("span");
          applyLanguage(body, lang);
          body.textContent = text;
          announcer.replaceChildren(prefix, body);
        } else {
          announcer.textContent = prefix + text;
        }
      }, 100);
    }

    // Drops an announcement still on its way and the last one's text, so neither is read over a new turn.
    function clearAnnouncement() {
      clearTimeout(announceTimer);
      announceTimer = null;
      announcer.replaceChildren();
    }

    function focusThread() {
      thread.setAttribute("tabindex", "-1");
      thread.focus({ preventScroll: true });
    }

    // Where the focus goes when the element that has it is about to be hidden: the ask box, or on touch screens the thread, because
    // focusing the ask box opens the on-screen keyboard over the answer.
    function focusAskBox() {
      if (coarsePointer) {
        focusThread();
        check.warmUp();
      } else {
        question.focus({ preventScroll: true });
      }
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
      if (matchButton) {
        matchButton.disabled = value || tooLong;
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

    // For when one box takes the other's place: what the line says is about the box that was there. An offer to undo "New chat" stays.
    function clearStatus() {
      if (status && !status.querySelector("[data-undo]")) {
        setStatus("");
      }
    }

    function transcript() {
      // One for each message: what the page made of a posting and its result is only there.
      var shown = thread.querySelectorAll(":scope > [data-message]");
      return state.messages.map(function (message, index) {
        if (message.kind === "visitor" && message.posting && jobMatch) {
          // Only the first line, as in the chat. The visitor has the rest, and it is long.
          return "You: " + visibleText(shown[index].querySelector("p"));
        }
        if (message.kind === "visitor") {
          return "You: " + message.text;
        }
        if (message.kind === "match") {
          return "Answer: " + jobMatch.text(shown[index]);
        }
        if (message.kind === "overview") {
          // The card as shown in the thread, so rules scoped to the thread apply too; every copy is the same card.
          var card = (thread && thread.querySelector("[data-overview]")) || overviewCard();
          return "Overview: " + (card ? visibleText(card) : "");
        }
        var cited = validSources(message.sources).map(function (source) { return source.title; });
        return "Answer: " + plainText(message.text) + (cited.length ? "\nSources: " + cited.join("; ") : "");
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
      saved.messages = saved.messages.map(function (message) {
        return message && message.kind === "match" ? jobMatch && validMatch(message) : message;
      }).filter(function (message) {
        return message && (message.kind === "overview" || message.kind === "match" || isText(message.text));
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

  // Answer text as a small, safe subset of Markdown. Never parsed as HTML: every element is made with createElement
  // and every piece of text set as a text node, so markup in an answer shows as text.
  //   Blocks: "#" to "######" headings (h3 for # and ##, h4 for deeper ones, so they sit under the page's own
  //   headings), "- ", "* " or "• " bulleted lists, "1. " or "1) " numbered lists, and paragraphs. Blank lines
  //   separate paragraphs; a single line break inside one is kept.
  //   Inline: **bold**, *italic*, `code`, [text](https://...) links, and bare web and email
  //   addresses as links. Links only ever go to http, https or mailto addresses.
  //   Anything else, such as a table or a horizontal rule, stays as plain text.
  function paragraphs(text) {
    var blocks = [];
    var paragraph = null;
    var list = null;
    var gap = false;
    String(text).replace(/\r\n?/g, "\n").split("\n").forEach(function (line) {
      var heading = HEADING.exec(line);
      var bullet = BULLET.exec(line);
      var numbered = NUMBERED.exec(line);
      if (line.trim() === "") {
        paragraph = null;
        // A blank line between items of the same kind keeps one list; anything else after it starts a new block.
        gap = true;
        return;
      } else if (heading) {
        paragraph = null;
        list = null;
        var level = heading[1].length <= 2 ? "h3" : "h4";
        var element = document.createElement(level);
        element.setAttribute("data-answer-heading", "");
        inline(element, heading[2].replace(/\s+#+\s*$/, ""));
        blocks.push(element);
      } else if (bullet || numbered) {
        paragraph = null;
        var tag = bullet ? "ul" : "ol";
        if (!list || list.tagName.toLowerCase() !== tag) {
          list = document.createElement(tag);
          list.setAttribute("data-answer-list", "");
          if (numbered && numbered[1] !== "1") {
            list.start = parseInt(numbered[1], 10);
          }
          blocks.push(list);
        }
        var item = document.createElement("li");
        inline(item, line.slice((bullet || numbered)[0].length));
        list.append(item);
      } else if (list && !gap && /^\s{2,}\S/.test(line)) {
        // An indented line under a list item continues that item.
        list.lastChild.append(document.createElement("br"));
        inline(list.lastChild, line.trim());
      } else {
        list = null;
        if (paragraph) {
          paragraph.append(document.createElement("br"));
        } else {
          paragraph = document.createElement("p");
          blocks.push(paragraph);
        }
        inline(paragraph, line.trim());
      }
      gap = false;
    });
    return blocks;
  }

  // Inline Markdown into parent. Bold, italic and links may hold other inline text; code holds text only. Inside a
  // link's text (inLink), addresses and links stay as text, so a link never holds another link.
  function inline(parent, text, inLink) {
    var last = 0;
    var match;
    INLINE.lastIndex = 0;
    while ((match = INLINE.exec(text)) !== null) {
      parent.append(text.slice(last, match.index));
      var element;
      if (inLink && (match[4] !== undefined || match[6] !== undefined || match[7] !== undefined)) {
        element = document.createTextNode(match[0]);
      } else if (match[1] !== undefined) {
        element = document.createElement("code");
        element.textContent = match[1];
      } else if (match[2] !== undefined) {
        element = document.createElement("strong");
        inline(element, match[2], inLink);
      } else if (match[3] !== undefined) {
        element = document.createElement("em");
        inline(element, match[3], inLink);
      } else if (match[4] !== undefined) {
        element = link(match[5]);
        inline(element, match[4], true);
      } else {
        element = link(match[6] || "mailto:" + match[7]);
        element.textContent = match[0];
      }
      parent.append(element);
      // Nested calls reset the shared pattern, so carry on from the end of this match.
      last = match.index + match[0].length;
      INLINE.lastIndex = last;
    }
    parent.append(text.slice(last));
  }

  function link(href) {
    var element = document.createElement("a");
    element.href = href;
    if (!/^mailto:/i.test(href)) {
      element.rel = "noopener noreferrer";
    }
    return element;
  }

  // Answer text without its Markdown marks, for the copied transcript.
  function plainText(text) {
    return paragraphs(text).map(function (block) {
      var tag = block.tagName.toLowerCase();
      if (tag === "ul" || tag === "ol") {
        return Array.prototype.map.call(block.children, function (item, index) {
          return (tag === "ol" ? block.start + index + ". " : "- ") + lines(item).replace(/\n/g, " ");
        }).join("\n");
      }
      return lines(block);
    }).join("\n\n");
  }

  // An element's text with each <br> as a line break.
  function lines(element) {
    var parts = [];
    (function walk(node) {
      node.childNodes.forEach(function (child) {
        if (child.nodeName === "BR") {
          parts.push("\n");
        } else if (child.nodeType === Node.TEXT_NODE) {
          parts.push(child.nodeValue);
        } else {
          walk(child);
          // A link written as [text](address) keeps its address.
          var href = child.nodeName === "A" ? child.getAttribute("href").replace(/^mailto:/, "") : "";
          if (href && child.textContent !== href) {
            parts.push(" (" + href + ")");
          }
        }
      });
    })(element);
    return parts.join("");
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
      // Whether a list item at this level has been shown yet; hidden ones don't count.
      var shownItem = false;
      node.childNodes.forEach(function (child) {
        if (child.nodeType === Node.TEXT_NODE) {
          parts.push(child.nodeValue);
        } else if (child.nodeType === Node.ELEMENT_NODE) {
          var display = window.getComputedStyle(child).display;
          if (display === "none") {
            return;
          }
          // List items shown on one line get their separators from CSS, and blocks from layout, so neither is in the
          // text: add them, so words from neighbouring items or blocks aren't run together.
          var block = display !== "contents" && display.indexOf("inline") !== 0;
          var item = child.tagName === "LI";
          if (item && shownItem) {
            parts.push("; ");
          } else if (block) {
            parts.push(" ");
          }
          walk(child);
          if (block) {
            parts.push(" ");
          }
          shownItem = shownItem || item;
        }
      });
    })(element);
    return parts.join("").replace(/\s+/g, " ").replace(/ ;/g, ";").trim();
  }

  // What a data-ask button asks: its value, or its text when it has none.
  function questionOf(button) {
    return button.getAttribute("data-ask") || label(button);
  }

  function label(element) {
    return (element.textContent || "").replace(/\s+/g, " ").trim();
  }

  function scrollTo(element, smooth) {
    if (element.scrollIntoView) {
      element.scrollIntoView({ block: "start", behavior: smooth ? "smooth" : "auto" });
    }
  }

  // How long movements take, in milliseconds, from the stylesheet's --onrecord-motion-time. 0 means no motion: the
  // visitor's device asks for less of it, or the stylesheet sets 0s or doesn't set it.
  function motionTime(element) {
    if (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
      return 0;
    }
    var value = window.getComputedStyle(element).getPropertyValue("--onrecord-motion-time").trim();
    var time = parseFloat(value) * (/ms$/i.test(value) ? 1 : 1000);
    return time > 0 ? time : 0;
  }

  // Makes a change to the page, then moves the element smoothly from where it was to where the change put it. The
  // change itself happens at once, so motion never holds anything up. moved() says, after the change, whether to.
  function glide(element, change, moved) {
    var time = element && element.animate ? motionTime(element) : 0;
    var before = time ? element.getBoundingClientRect().top : 0;
    change();
    var distance = time && moved() ? before - element.getBoundingClientRect().top : 0;
    if (distance) {
      element.animate([{ transform: "translateY(" + distance + "px)" }, { transform: "none" }],
        { duration: time * 1.5, easing: "cubic-bezier(0.2, 0, 0, 1)" });
    }
  }

  // A page address from the site's markup, resolved against this page. Only http and https are kept, so a stray
  // "javascript:" value can't become a link; anything else falls back to the default resume page.
  function pageUrl(value) {
    var url = null;
    try {
      url = new URL(value, document.baseURI);
    } catch (error) {
      url = null;
    }
    if (!url || (url.protocol !== "http:" && url.protocol !== "https:")) {
      url = new URL("resume/", document.baseURI);
    }
    url.hash = "";
    return url;
  }

  // Sources from the API or a saved chat, keeping only well-formed ones: { kind: "project" | "role", title, anchor }.
  function validSources(sources) {
    if (!Array.isArray(sources)) {
      return [];
    }
    return sources.filter(function (source) {
      return source && (source.kind === "project" || source.kind === "role")
        && isText(source.title) && isText(source.anchor) && source.anchor.indexOf(source.kind + "-") === 0;
    }).map(function (source) {
      return { kind: source.kind, title: source.title, anchor: source.anchor };
    });
  }

  function isText(value) {
    return typeof value === "string" && value.length > 0;
  }

  function validLanguage(value) {
    return typeof value === "string" && LANGUAGE_TAG.test(value.trim()) ? value.trim() : null;
  }

  function textDirection(tag) {
    try {
      var locale = new Intl.Locale(tag);
      var info = typeof locale.getTextInfo === "function" ? locale.getTextInfo() : locale.textInfo;
      if (info && (info.direction === "rtl" || info.direction === "ltr")) {
        return info.direction;
      }
    } catch (error) { /* fall back to HTML dir="auto" when Intl.Locale textInfo is unavailable */ }
    return null;
  }

  function samePageLanguage(tag) {
    var page = html.lang || "en";
    try {
      var a = new Intl.Locale(page).maximize();
      var b = new Intl.Locale(tag).maximize();
      return a.language === b.language && a.script === b.script;
    } catch (error) {
      return page.toLowerCase() === tag.toLowerCase();
    }
  }

  // Marks an answer block or suggestion chip when its language differs from the page's own language (WCAG 3.1.2).
  function applyLanguage(element, language) {
    if (!language || samePageLanguage(language)) {
      return;
    }
    element.setAttribute("lang", language);
    var dir = textDirection(language);
    var pageDir = textDirection(html.lang || "en") || "ltr";
    if (dir === "rtl" || (dir === "ltr" && pageDir === "rtl")) {
      element.setAttribute("dir", dir);
    } else if (!dir) {
      element.setAttribute("dir", "auto");
    }
  }

  // Points a link at the resume section that a source names.
  function linkToSource(link, source, resumeUrl) {
    var target = new URL(resumeUrl.href);
    target.hash = encodeURIComponent(source.anchor);
    link.href = target.href;
    link.setAttribute("data-source", source.kind);
  }

  // A number as the page's language writes it: 8,000.
  function count(number) {
    try {
      return new Intl.NumberFormat(html.lang || "en").format(number);
    } catch (error) {
      return String(number);
    }
  }

  // Names in a sentence, as the page's language joins them: C#, .NET, and Azure SQL.
  function listed(names) {
    try {
      return new Intl.ListFormat(html.lang || "en").format(names);
    } catch (error) {
      return names.join(", ");
    }
  }

  // --- Job match --------------------------------------------------------------------------------------------------
  //
  // How a posting and its result look in the chat. The page's <template>s hold the markup and every word, so a site can change both. A copy
  // gets the posting's and the record's own words where a {word} is, always as text, and loses the parts it doesn't need.

  // Projects shown at first beside a line, and beside the closest work that AI picked for it, and the longest line that can be asked about.
  var PROJECTS_SHOWN = 3;
  var CLOSEST_SHOWN = 2;
  var LONGEST_LINE_TO_ASK = 300;

  // A result from the API or a saved chat, keeping only its well-formed parts; null when no line is left.
  function validMatch(match) {
    var list = function (value) { return Array.isArray(value) ? value : []; };
    var sources = function (value) {
      return list(value).filter(function (source) {
        return validSources([source]).length;
      }).map(function (source) {
        return { kind: source.kind, title: source.title, anchor: source.anchor, skills: list(source.skills).filter(isText) };
      });
    };
    // Work that AI picked. A row has to say what it shows, and a sentence where it comes from.
    var related = function (value) {
      return value.filter(function (row) {
        return row && (row.link === "related" || row.link === "closest");
      }).map(function (row) {
        var from = sources(row.sources);
        // The sentence is from the first source, so without that one it would stand under another.
        var hasFirst = sources(list(row.sources).slice(0, 1)).length;
        return {
          link: row.link,
          skills: list(row.skills).filter(isText),
          quote: hasFirst && isText(row.quote) ? row.quote : null,
          sources: from,
          notes: list(row.notes).filter(function (note) { return note && isText(note.skill) && isText(note.note); })
            .map(function (note) { return { skill: note.skill, note: note.note }; }),
        };
      }).filter(function (row) { return row.skills.length || row.sources.length; });
    };
    var requirements = list(match.requirements).filter(function (line) {
      return line && isText(line.text);
    }).map(function (line) {
      return {
        text: line.text,
        niceToHave: line.niceToHave === true,
        matches: list(line.matches).filter(function (match) {
          return match && isText(match.skill) && Number.isInteger(match.start) && Number.isInteger(match.length)
            && match.start >= 0 && match.length > 0 && match.start + match.length <= line.text.length;
        }).map(function (match) {
          return { start: match.start, length: match.length, skill: match.skill, status: match.status, note: isText(match.note) ? match.note : null };
        }),
        sources: sources(line.sources),
        // Null means that AI didn't look at the line, and an empty list that it found nothing.
        related: Array.isArray(line.related) ? related(line.related) : null,
      };
    });
    return requirements.length ? { kind: "match", requirements: requirements, skipped: list(match.skipped).filter(isText) } : null;
  }

  // The functions that make and read those parts, or null when the page lacks a template or one of the places that no line can do without.
  function jobMatchParts(app, resumeUrl, maxQuestion) {
    var places = {
      "posting": ["p"],
      "match": ["found", "listed", "open"].map(function (group) { return '[data-match-group="' + group + '"] [data-match-rows]'; }),
      "match-row": ["[data-match-line] [data-match-text]"],
    };
    var templates = {};
    var missing = [];
    Object.keys(places).forEach(function (name) {
      var template = app.querySelector('template[data-template="' + name + '"]');
      templates[name] = template && template.content;
      places[name].forEach(function (place) {
        if (!template || !template.content.querySelector(place)) {
          missing.push(name + ": " + place);
        }
      });
    });
    if (missing.length) {
      console.error("The page can't show what is on record for a job posting, because its templates lack " + missing.join(", ")
        + ". See docs/chat-front-end.md, \"The wording of a result\".");
      return null;
    }

    // A page from before AI looked at the lines has no place for what it picked, and shows the matching words only.
    var showsRelated = !!templates["match"].querySelector('[data-match-group="related"] [data-match-rows]')
      && !!templates["match-row"].querySelector("[data-match-related] [data-match-project] a");

    function copyOf(name) {
      return document.importNode(templates[name], true);
    }

    // The visitor's message: the posting's first line, with the whole text folded away.
    function posting(text) {
      var title = titleOf(text);
      var part = copyOf("posting");
      only(part, "[data-posting-text]", title !== text);
      fill(part, { title: title, posting: text });
      return part;
    }

    function result(match) {
      var part = copyOf("match");
      var requirements = showsRelated ? match.requirements
        : match.requirements.map(function (line) { return Object.assign({}, line, { related: null }); });
      var read = requirements.some(function (line) { return line.related; });
      var project = topProject(requirements, inView);
      only(part, "[data-match-with-ai]", read);
      only(part, "[data-match-without-ai]", !read);
      var skipped = match.skipped.length;
      only(part, "[data-match-top]", project);
      only(part, "[data-match-skipped]", skipped);
      only(part, "[data-one]", skipped === 1);
      only(part, "[data-many]", skipped > 1);
      var addSkipped = repeater(part, "[data-match-skipped-line]");
      fill(part, { project: project, count: count(skipped) });
      match.skipped.forEach(function (line) { addSkipped({ line: line }); });

      // What is required comes first in each group. The sort is stable, so the posting's order is kept otherwise.
      var lines = requirements.slice().sort(function (a, b) { return a.niceToHave - b.niceToHave; });
      part.querySelectorAll("[data-match-group]").forEach(function (group) {
        var rows = lines.filter(function (line) { return groupOf(line) === group.getAttribute("data-match-group"); });
        if (!rows.length) {
          group.remove();
          return;
        }
        rows.forEach(function (line) { group.querySelector("[data-match-rows]").append(row(line, read)); });
      });
      return part;
    }

    // Whether a click can open the rest of the projects, for the ones that the line's words match or the ones that AI picked.
    function canOpenMore(ofRelated) {
      return Array.from(templates["match-row"].querySelectorAll("[data-match-more] button")).some(function (button) {
        return !!button.closest("[data-match-related]") === ofRelated;
      });
    }

    // How many projects are in view before a click. Without the button that opens the rest, all of them.
    function matchedAtFirst(line) {
      return canOpenMore(false) ? projectsToShow(line.sources, evidencedIn(line), PROJECTS_SHOWN) : line.sources.length;
    }

    function relatedAtFirst(work) {
      var most = work.link === "closest" ? CLOSEST_SHOWN : PROJECTS_SHOWN;
      return canOpenMore(true) ? projectsToShow(work.sources, skillsOf(work.sources), most) : work.sources.length;
    }

    // The titles of the projects that are in view beside a line.
    function inView(line) {
      return (line.related || []).reduce(function (sources, work) {
        return sources.concat(work.sources.slice(0, relatedAtFirst(work)));
      }, line.sources.slice(0, matchedAtFirst(line))).filter(function (source) {
        return source.kind === "project";
      }).map(function (source) { return source.title; });
    }

    // Takes the places for projects out of a part, and gives a function that puts links to them there, with the ones past the first few
    // behind a button. named is how many skills they show together: a project that shows only some of them says which, and one that comes
    // without any has nothing to say there.
    function projectList(part) {
      var addProject = repeater(part, "[data-match-project]");
      var addMore = repeater(part, "[data-match-more]");
      return function (sources, visible, named, text) { addProjects(addProject, addMore, sources, visible, named, text); };
    }

    function addProjects(addProject, addMore, sources, visible, named, text) {
      var folded = [];
      sources.forEach(function (source, index) {
        var item = addProject({ title: source.title, skills: listed(source.skills) });
        if (!item) {
          return;
        }
        var link = item.querySelector("a");
        if (link) {
          linkToSource(link, source, resumeUrl);
        }
        only(item, "[data-match-some]", source.skills.length && source.skills.length < named);
        if (index >= visible) {
          item.hidden = true;
          folded.push(item);
        }
      });
      var more = folded.length ? addMore({ count: count(folded.length), line: text }) : null;
      if (more) {
        more.querySelector("button").addEventListener("click", function () {
          folded.forEach(function (item) { item.hidden = false; });
          more.remove();
          var first = folded[0].querySelector("a");
          if (first) {
            first.focus();
          }
        });
      }
    }

    // read says whether AI looked at any line of the posting. Then a line that it didn't get to says so.
    function row(line, read) {
      var part = copyOf("match-row");
      var words = matchedWords(line);
      var evidenced = evidencedIn(line);
      var addRelated = repeater(part, "[data-match-related]");
      only(part, "[data-match-optional]", line.niceToHave);
      only(part, "[data-match-words]", words.length);
      only(part, "[data-match-shown]", line.sources.length);
      only(part, "[data-match-unread]", read && !line.related);
      var addAlias = repeater(part, "[data-match-as]");
      var showProjects = projectList(part);
      var addNote = repeater(part, "[data-match-note]");
      var ask = part.querySelector("[data-ask]");
      var work = workToAskAbout(line);
      var askAboutIt = ask && work ? ask.getAttribute("data-ask-" + work.link) : null;
      if (askAboutIt) {
        ask.setAttribute("data-ask", askAboutIt);
      }
      fill(part, { line: line.text, words: listed(words.map(function (place) { return line.text.slice(place.start, place.end); })), work: work ? work.name : "" });
      highlight(part.querySelector("[data-match-text]"), line.text, words);
      only(part, "[data-ask]", ask && line.text.length <= LONGEST_LINE_TO_ASK
        && (maxQuestion <= 0 || questionOf(ask).length <= maxQuestion));

      showProjects(line.sources, matchedAtFirst(line), evidenced.length, line.text);
      skillsIn(line).forEach(function (skill) {
        var terms = termsFor(line, skill.skill);
        if (terms.length && !terms.some(function (term) { return term.toLowerCase() === skill.skill.toLowerCase(); })) {
          addAlias({ words: listed(terms), skill: skill.skill });
        }
        // The projects beside the line are for its other skills. Without any, the group's heading says so.
        var unshown = evidenced.length > 0 && !isEvidenced(skill);
        var note = unshown || skill.note ? addNote({ skill: skill.skill, note: skill.note || "" }) : null;
        if (note) {
          only(note, "[data-match-unshown]", unshown);
        }
      });
      (line.related || []).forEach(function (work) { related(addRelated, work, line.text); });
      return part;
    }

    // Work that AI picked for a line: its label, the skills, the projects or the role, and one sentence from the first of those.
    function related(add, work, text) {
      var shown = skillsOf(work.sources);
      var part = add({});
      if (!part) {
        return;
      }
      var showProjects = projectList(part);
      var addNote = repeater(part, "[data-match-note]");
      part.setAttribute("data-link", work.link);
      only(part, "[data-match-is-related]", work.link === "related");
      only(part, "[data-match-is-closest]", work.link === "closest");
      only(part, "[data-match-skills]", work.skills.length);
      only(part, "[data-match-quote]", work.quote);
      only(part, "[data-match-first]", work.sources.length > 1);
      fill(part, { skills: listed(work.skills), quote: work.quote || "" });
      showProjects(work.sources, relatedAtFirst(work), shown.length, text);
      work.skills.forEach(function (skill) {
        var unshown = shown.indexOf(skill) === -1;
        var own = work.notes.find(function (note) { return note.skill === skill; });
        var note = unshown || own ? addNote({ skill: skill, note: own ? own.note : "" }) : null;
        if (note) {
          only(note, "[data-match-unshown]", unshown);
        }
      });
    }

    // What a screen reader hears when the result arrives: its heading and introduction. The lines are there to move through.
    function spoken(element) {
      return textsIn(element.querySelector("[data-match-intro]")).join(". ");
    }

    // The result as plain text, in the page's own words: each group's heading and note, then its lines with what is under them.
    function text(element) {
      var parts = textsIn(element.querySelector("[data-match-intro]"));
      element.querySelectorAll("[data-match-group]").forEach(function (group) {
        parts.push("");
        Array.prototype.forEach.call(group.children, function (child) {
          if (!child.matches("[data-match-rows]")) {
            parts.push(visibleText(child));
            return;
          }
          Array.prototype.forEach.call(child.children, function (row) {
            var line = row.querySelector("[data-match-line]");
            parts.push("- " + visibleText(line));
            Array.prototype.forEach.call(row.children, function (under) {
              if (under.matches("[data-match-related]")) {
                Array.prototype.forEach.call(under.children, function (piece) { parts.push("  " + visibleText(piece)); });
              } else if (!under.contains(line)) {
                parts.push("  " + visibleText(under));
              }
            });
          });
        });
      });
      return parts.join("\n");
    }

    return { posting: posting, result: result, spoken: spoken, text: text };
  }

  function textsIn(element) {
    return element ? Array.prototype.map.call(element.children, function (child) { return visibleText(child); }) : [];
  }

  // Which group a line goes in: a project shows one of its skills, its skills are only listed, AI picked something, or none of those.
  function groupOf(line) {
    return line.matches.some(isEvidenced) ? "found" : line.matches.length ? "listed" : line.related && line.related.length ? "related" : "open";
  }

  // What a question about the line can start from: the skills that AI picked first, or else the project or employer that its sentence is
  // from. Null when there is none. A role without a sentence only answers a line about years.
  function workToAskAbout(line) {
    var work = (line.related || []).find(function (row) { return row.skills.length || row.quote; });
    return work ? { link: work.link, name: listed(work.skills.length ? work.skills : [work.sources[0].title]) } : null;
  }

  function isEvidenced(match) {
    return match.status === "Evidenced";
  }

  // The line's skills, once each, in the order in which it names them.
  function skillsIn(line) {
    return line.matches.filter(function (match, index) {
      return line.matches.findIndex(function (other) { return other.skill === match.skill; }) === index;
    });
  }

  // Words in the line that matched a skill, once each (ignoring case), in the order they appear.
  function termsFor(line, skill) {
    var seen = [];
    return line.matches.slice().sort(function (a, b) { return a.start - b.start; })
      .filter(function (match) { return match.skill === skill; })
      .map(function (match) { return line.text.slice(match.start, match.start + match.length); })
      .filter(function (term) {
        var key = term.toLowerCase();
        if (seen.indexOf(key) !== -1) {
          return false;
        }
        seen.push(key);
        return true;
      });
  }

  // Those of them that a project shows, by name.
  function evidencedIn(line) {
    return skillsIn(line).filter(isEvidenced).map(function (skill) { return skill.skill; });
  }

  // The skills that the projects show, once each.
  function skillsOf(sources) {
    return Array.from(new Set(sources.reduce(function (skills, source) { return skills.concat(source.skills); }, [])));
  }

  // As many projects as most says, more when it takes more to show every skill, and never "1 more".
  function projectsToShow(sources, skills, most) {
    var missing = skills;
    var needed = 0;
    sources.forEach(function (source, index) {
      var left = missing.filter(function (skill) { return source.skills.indexOf(skill) === -1; });
      if (left.length < missing.length) {
        needed = index + 1;
      }
      missing = left;
    });
    var shown = Math.max(most, needed);
    return sources.length - shown > 1 ? shown : sources.length;
  }

  // The title of the project that is in view beside the most lines, the first of them when there are several. Null when there is none.
  function topProject(lines, inView) {
    var times = new Map();
    lines.forEach(function (line) {
      new Set(inView(line)).forEach(function (title) {
        times.set(title, (times.get(title) || 0) + 1);
      });
    });
    var most = Math.max.apply(null, Array.from(times.values()));
    return Array.from(times.keys()).find(function (title) { return times.get(title) === most; }) || null;
  }

  // The places in a line where a word matched, in order. Two that share a word, as "Microsoft Azure" and "Azure SQL" can, become one.
  function matchedWords(line) {
    var places = [];
    line.matches.slice().sort(function (a, b) { return a.start - b.start; }).forEach(function (match) {
      var last = places[places.length - 1];
      var end = match.start + match.length;
      if (last && match.start < last.end) {
        last.end = Math.max(last.end, end);
      } else {
        places.push({ start: match.start, end: end });
      }
    });
    return places;
  }

  function highlight(element, text, places) {
    var last = 0;
    places.forEach(function (place) {
      var mark = document.createElement("mark");
      mark.textContent = text.slice(place.start, place.end);
      element.append(text.slice(last, place.start), mark);
      last = place.end;
    });
    element.append(text.slice(last));
  }

  // The posting's first line, without the marks of a heading or a bullet, and cut after about 80 characters.
  function titleOf(text) {
    var first = text.split("\n").map(function (line) {
      return line.replace(/^[\s#>*•·-]+|[\s*]+$/g, "");
    }).find(isText) || text;
    var letters = Array.from(first);
    return letters.length <= 80 ? first : letters.slice(0, 80).join("").replace(/\s+\S*$/, "") + "…";
  }

  // --- Filling a copied template

  // Leaves out the part that a selector finds, unless it is needed.
  function only(part, selector, needed) {
    var element = part.querySelector(selector);
    if (element && !needed) {
      element.remove();
    }
  }

  // Takes the part that a selector finds out of its place, and gives a function that puts a filled copy of it there each time.
  function repeater(part, selector) {
    var element = part.querySelector(selector);
    if (!element) {
      return function () { return null; };
    }
    var place = document.createTextNode("");
    element.replaceWith(place);
    return function (words) {
      var copy = element.cloneNode(true);
      fill(copy, words);
      place.before(copy);
      return copy;
    };
  }

  // Puts words where a template has a {word}, in its text, data-ask and aria-label. What goes in is never searched again, so a posting
  // with "{line}" in it stays as it is.
  function fill(part, words) {
    var put = function (text) {
      return text.replace(/\{(\w+)\}/g, function (whole, word) {
        return Object.prototype.hasOwnProperty.call(words, word) ? words[word] : whole;
      });
    };
    var texts = document.createTreeWalker(part, NodeFilter.SHOW_TEXT);
    while (texts.nextNode()) {
      texts.currentNode.nodeValue = put(texts.currentNode.nodeValue);
    }
    // The part is an element when it is a repeated one, which can have such an attribute itself.
    var elements = Array.from(part.querySelectorAll("*")).concat(part.nodeType === Node.ELEMENT_NODE ? part : []);
    ["data-ask", "aria-label"].forEach(function (name) {
      elements.forEach(function (element) {
        if (element.hasAttribute(name)) {
          element.setAttribute(name, put(element.getAttribute(name)));
        }
      });
    });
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
      var response = await fetch(challengeUrl, { credentials: "omit", cache: "no-store", referrerPolicy: "no-referrer" });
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
        referrerPolicy: "no-referrer",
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

  // The ?from= tag of the page address, when it has the shape of a tag (^[a-z0-9-]{1,24}$, any case); otherwise null.
  function linkSource() {
    try {
      var tag = (new URL(window.location.href).searchParams.get("from") || "").trim().toLowerCase();
      return /^[a-z0-9-]{1,24}$/.test(tag) ? tag : null;
    } catch (error) {
      return null;
    }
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
