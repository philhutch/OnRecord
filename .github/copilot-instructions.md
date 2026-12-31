# Copilot instructions

Follow [AGENTS.md](../AGENTS.md) for all changes and pull request reviews in this repository, including its **Review style** section (label, verdict, Blocking / Should fix / Nit).

Key checks for every review and contribution:

- **Generic engine only:** never include a real person's data, real employers/clients, or personal site plans in code, tests, docs, issues, PR descriptions or commit messages. Use only fictional examples (Contoso, Fabrikam, Northwind and `examples/jordan-sample/`).
- **Clean Architecture boundaries:** `OnRecord.Domain` has no project dependencies; `OnRecord.Application` depends only on `OnRecord.Domain`; `OnRecord.Infrastructure` implements application ports; hosts (`OnRecord.McpServer`, etc.) only wire dependencies and expose endpoints/tools.
- **Deterministic lookups:** `RecordQueries` must stay deterministic with no language model calls.
- **No hard-coded language handling:** don't add word lists, rules per language, or number, date and script formats, and don't ask for them in a review. Name the risk and suggest a live eval case or an exact text comparison.
- **Format changes stay in sync:** any change to the knowledge schema must update `docs/knowledge-format.md` and `examples/jordan-sample/`.
- **Verification:** `dotnet test OnRecord.slnx` and `scripts/privacy-check.sh --all` must pass.
