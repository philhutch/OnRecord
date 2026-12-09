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
- **No language model in the lookups.** `RecordQueries` is deterministic; the chatbot and MCP server call it as tools.
- **Tests:** xUnit, one test project per layer. Run `dotnet test OnRecord.slnx`. Every change to the knowledge format updates `docs/knowledge-format.md` and the example person.
