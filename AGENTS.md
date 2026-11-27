# Instructions for AI assistants

OnRecord is a generic engine. It must never contain a real person's data.

- **Examples are made up.** Use the fictional companies Contoso, Fabrikam and Northwind, and the person in `examples/jordan-sample/`. Never copy text from a real resume, profile or private repository into this repo, including tests, docs and commit messages.
- **Run the privacy check** before committing: `scripts/privacy-check.sh`. Enable the hook once per clone with `git config core.hooksPath .githooks`.
- **Clean Architecture dependency rule:** `OnRecord.Domain` depends on nothing. `OnRecord.Application` depends only on Domain and defines ports (interfaces) such as `IKnowledgeStore`. `OnRecord.Infrastructure` implements those ports. Hosts (MCP server, chat API, Azure Functions) only wire things together.
- **No language model in the lookups.** `RecordQueries` is deterministic; the chatbot and MCP server call it as tools.
- **Tests:** xUnit, one test project per layer. Run `dotnet test OnRecord.slnx`. Every change to the knowledge format updates `docs/knowledge-format.md` and the example person.
