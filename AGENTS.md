# Instructions for AI assistants

OnRecord is a generic engine. It must never contain a real person's data.

- **Examples are made up.** Use the fictional companies Contoso, Fabrikam and Northwind, and the person in `examples/jordan-sample/`. Never copy text from a real resume, profile or private repository into this repo, including tests, docs and commit messages.
- **Product design lives here; personal plans don't.** Generic product design (how the engine, chat front end and site template work, the reasons for each choice, and mockups) belongs in `docs/`, written with the made-up examples, so any developer can follow the planning. Ideas, plans, decisions, copy and preferences about a particular person's site belong in that person's private site repository, not here. That includes issues, pull request descriptions and commit messages. This repo holds only the product: code, format and design docs, made-up examples and these rules.
- **Engine work lives in this repo's issues.** Each piece of engine work gets a to-do issue here, so the issues are the source of truth for what's being built and any reviewer can see it. Word issues generically, using the made-up examples, with no real person's data or plans.
- **Check live issues and PRs first.** At the start of a session, run `gh issue list` and `gh pr list` (including Draft PRs) before filing an issue or starting work, to avoid duplicates and colliding branches.
- **Branches and pull requests:** name branches `<assistant>/<topic>` in lowercase kebab-case, for example `claude/mcp-server-host` or `chatgpt/faq-wording`. Never push directly to `main` or to another contributor's PR branch. Open one pull request per branch, link the tracking issue (`Closes #N` when complete), and leave review feedback as PR comments.
- **Multi-session work in progress:** push unfinished work as a **Draft PR** and leave a short status / next-step note on the PR or issue when pausing, so another session can pick it up cleanly.
- **Run the privacy check** before committing: `scripts/privacy-check.sh`. Enable the hook once per clone with `git config core.hooksPath .githooks`.
- **Clean Architecture dependency rule:** `OnRecord.Domain` depends on nothing. `OnRecord.Application` depends only on Domain and defines ports (interfaces) such as `IKnowledgeStore`. `OnRecord.Infrastructure` implements those ports. Hosts (MCP server, chat API, Azure Functions) only wire things together.
- **No language model in the lookups.** `RecordQueries` is deterministic; the chatbot and MCP server call it as tools. Optional local search (`docs/search.md`) uses a small AI model only to suggest where to look (via the chat's search note and the optional `search_record` tool in Chat and MCP), and in a job match to order the projects that a lookup found: it never answers, and a hint is never evidence.
- **No new hard-coded language handling.** Don't add code that has to know how a language works: word or phrase lists, rules per language, or number, date and script formats. Such rules never cover every case. Use the platform's own language support, exact text comparison, or the chat model with a live eval case. The English lists that read job postings (`docs/job-match.md`) are an existing exception; don't start new ones.
- **Follow the design guide.** Read `docs/design.md` before changing a page, a template or `onrecord.css`, and check front-end pull requests against it. A change to the style updates the guide in the same pull request.
- **Tests:** xUnit, one test project per layer. Run `dotnet test OnRecord.slnx`. Every change to the knowledge format updates `docs/knowledge-format.md` and the example person.

## Review style

Applies to every assistant reviewing a pull request here, and to self-review before opening one.

- **Check the fix against the linked issue.** Verify the acceptance criteria and test variations of the reported failure, including edge cases. If a case the PR aims to fix still fails, tag it **Blocking**, even if the bug predates the PR. Suggest a separate issue for pre-existing bugs outside the PR's scope.
- **Check follow-up changes for regressions.** Verify that the original failure is fixed, then test related cases that worked before the change.
- **Label the review.** When several assistants share one GitHub account, start with a heading that names the reviewer, for example `### Antigravity review` or `**Claude:**`.
- **Lead with a verdict** in one line: **Ready to merge**, **Needs changes** or **Comments only**. A reviewer never approves or merges; only the repository owner's merge counts as approval.
- **Tag every finding** with one of:
  - **Blocking:** a violation of a rule in this file (real personal data or personal site plans, a dependency that crosses the Clean Architecture layers, a language model in the lookups, a format change without the docs and example), a failing test or check, a bug that gives a wrong answer, or a case the PR aims to fix that still fails.
  - **Should fix:** a real problem that doesn't meet the **Blocking** criteria, such as unclear wording, a missing test or an edge case. The owner decides whether it holds up the merge.
  - **Nit:** optional polish, such as style or word choice. Group nits in one comment.
- **Don't ask for language rules.** Before posting a finding, check whether its fix would need the code that "No new hard-coded language handling" rules out. If so, name the accuracy risk plainly, and suggest a live eval case or an exact text comparison instead. Don't ask for removed language rules to come back.
- **Point to the line and the source.** Comment inline where possible, and cite the rule or evidence behind the finding (a section of this file, a doc, a test). Offer a fix, using a GitHub suggestion block for small text changes.
- **Don't repeat sensitive text.** When flagging a privacy problem, point to the line and name the rule; don't quote the confidential detail back in the comment.
- **Don't edit the PR.** Leave comments instead of pushing to another assistant's branch, and don't restate what CI already reports.
- **Keep it short.** Say what is fine in one line at most; spend the words on findings.
