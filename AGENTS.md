# Instructions for AI assistants

OnRecord is a generic engine. It must never contain a real person's data.

- **Examples are made up.** Use the fictional companies Contoso, Fabrikam and Northwind, and the person in `examples/jordan-sample/`. Never copy text from a real resume, profile or private repository into this repo, including tests, docs and commit messages.
- **No personal plans or decisions.** Ideas, plans, decisions and preferences about a particular person's site belong in that person's private site repository, not here. That includes issues, pull request descriptions and commit messages. This repo holds only the product: code, format docs, made-up examples and these rules.
- **Engine work lives in this repo's issues.** Each piece of engine work gets a to-do issue here, so the issues are the source of truth for what's being built and any reviewer can see it. Word issues generically, using the made-up examples, with no real person's data or plans.
- **Branches:** name them `<assistant>/<topic>` in lowercase kebab-case, for example `claude/mcp-server-host` or `chatgpt/faq-wording`. One branch per pull request.
- **Run the privacy check** before committing: `scripts/privacy-check.sh`. Enable the hook once per clone with `git config core.hooksPath .githooks`.
- **Clean Architecture dependency rule:** `OnRecord.Domain` depends on nothing. `OnRecord.Application` depends only on Domain and defines ports (interfaces) such as `IKnowledgeStore`. `OnRecord.Infrastructure` implements those ports. Hosts (MCP server, chat API, Azure Functions) only wire things together.
- **No language model in the lookups.** `RecordQueries` is deterministic; the chatbot and MCP server call it as tools.
- **Tests:** xUnit, one test project per layer. Run `dotnet test OnRecord.slnx`. Every change to the knowledge format updates `docs/knowledge-format.md` and the example person.
