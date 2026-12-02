# OnRecord

An engine for a personal career site that answers questions about you: a chatbot for visitors and an MCP server for recruiters' AI tools. It only ever answers from what you have put **on the record**, a folder of reviewed facts, and says plainly when something isn't there.

> Status: early and private.

## How it fits together

```
knowledge folder ──► FileKnowledgeStore ──► RecordQueries ──► MCP server tools
 (yaml + markdown)     (Infrastructure)      (Application)  └► chatbot tools
```

| Project | Role |
| --- | --- |
| `OnRecord.Domain` | The knowledge model (profile, roles, projects, skills, FAQ, disclosure policy) and its validation. No dependencies. |
| `OnRecord.Application` | Ports such as `IKnowledgeStore`, and `RecordQueries`: deterministic lookups that back every tool. |
| `OnRecord.Infrastructure` | Adapters. `FileKnowledgeStore` reads and validates a knowledge folder. |
| `OnRecord.McpServer` | Host. Serves the lookups as MCP tools over Streamable HTTP at `/mcp`. |

`RecordQueries` provides `GetProfile`, `ListExperience`, `GetProject`, `FindEvidence(skill)`, `MatchRequirements(requirements)` and `CheckQuestion(question)`. `MatchRequirements` pairs each job requirement with the best projects that show it (three by default), lists each project once for all the requirements, and reports "not on record" instead of guessing. `CheckQuestion` runs before the bot answers: it returns the approved FAQ answers and declined topics whose keywords appear in the question as whole words and phrases, approved answers first. They are candidates: the bot confirms one fits what was asked before giving its reply word for word. `GetProject` matches title words in any order, so "order migration" finds "Live migration of the order platform to Azure SQL".

## MCP server

The server loads one knowledge folder at startup and stops if the folder doesn't validate. It has six read-only tools: `get_profile`, `list_experience`, `get_project`, `find_evidence`, `match_requirements` and `check_question`. When a client connects, it gets instructions built from the folder's policy: answer only from the tools, the reply to give when something isn't on record, and the topics to decline. Answers are compact JSON with no repeated fields, since every byte costs the calling AI tokens. It keeps no sessions (stateless HTTP), so it can run on any host that runs ASP.NET Core.

Run it against the example person:

```
dotnet run --project src/OnRecord.McpServer
```

It listens on `http://localhost:5080/mcp`. Try it with the MCP Inspector (`npx @modelcontextprotocol/inspector`), or add it to an MCP client as a Streamable HTTP server. To serve another folder, set `Knowledge__Path`:

```
Knowledge__Path=/path/to/knowledge dotnet run --project src/OnRecord.McpServer --no-launch-profile
```

## Your own knowledge

See [docs/knowledge-format.md](docs/knowledge-format.md) and the made-up example in [examples/jordan-sample](examples/jordan-sample). Keep your real knowledge folder in a separate, private repository; this one stays free of personal data.

## Development

```
dotnet test OnRecord.slnx
git config core.hooksPath .githooks      # once per clone: privacy check before each commit
```

The privacy check blocks commits that contain keys or any term from `.privacy/denylist.txt` (git-ignored) or the `PRIVACY_DENYLIST` CI secret.

## License

MIT
