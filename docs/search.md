# Local AI search

Visitors don't use the record's own words. "How do you stop one customer from seeing another's data?" is a question about a project whose page says "tenant" and "query filter". The lookups match words and aliases, so without help the chat model may miss that project and answer that it isn't on record.

The local search closes that gap. It runs a small AI model inside the host and tells the model where on record to look — through an automatic note and an optional `search_record` tool in the chat API, and optionally through the same `search_record` tool in the MCP server. In the chat API, it also [puts projects in order](#in-a-job-match) when a visitor pastes a job posting.

## What happens to a question

1. **At startup**, the chat API splits every role and project into short passages, each project passage starting with its title, and turns each into a vector with [all-MiniLM-L6-v2](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2). Texts with a similar meaning get similar vectors.
2. **For each question**, `RecordSearch` scores every passage: 80% for how close it is in meaning, 20% for the words it shares with the question (BM25, which counts a rare word for more than a common one).
3. The best three roles or projects become **hints**, if they score at least 0.29 and at least 65% of the best one. Often there are fewer, or none.
4. The hints go to the chat model in a note after the question. A hint is a lookup to make: `list_experience` for a role, or `get_project` with a numbered reference such as `search-match-1`. The chat API swaps the reference for the project's id when the model makes the call.
5. When a visitor writes in another language, or describes work in other words on a follow-up, the automatic note on raw visitor text can miss. When search is on, the chat model also has the `search_record(query)` tool so it can search with a short query in the record's language and get back the same turn-scoped `search-match-N` hints.
6. When the question names one to three skills on record, the note asks for `find_evidence` on each in the visitor's own words, even when there are no hints. For a broad question such as "What has Jordan built on Azure?", it asks for up to five examples in one short sentence each. The API returns up to `Chat:MaxSources` source links per answer (four by default).
7. The search can miss. The note says to go through `list_experience`, which shows every project, before the not-on-record reply. When there are no hints and the question names no skill, that is all the note says.
8. The chat model looks the work up with the usual tools, and answers from what they return.

## In the MCP server

When `Mcp:Search:ModelPath` is configured, the MCP server exposes the same `search_record(query)` tool (read-only, stateless). Because MCP clients are stateless and already receive real ids from `list_experience`, `search_record` returns `{ kind, id }` hints only (no title, summary or story) with a note telling the client to call `get_project` or `list_experience` before answering. When `Mcp:Search:ModelPath` is left unset (the default), `search_record` is not advertised and the search model is never loaded, so startup time and memory stay unchanged.

## Rules it keeps

- **A hint is not evidence.** Only a lookup is. In the chat API, `search_record` is explicitly exempted from evidence counting: an answer that rests on a hint alone is replaced by the not-on-record reply.
- **A hint says nothing about the match.** In the chat API, neither the note nor `search_record` holds an id, a title or any other text from the record. A skill is there only because the visitor named it. Even an id such as `atlas-rollout` is a name that the model could use without looking it up, so it learns the name from the lookup. The visitor never sees the note, and it isn't kept in the conversation. In the stateless MCP server, `search_record` returns `{ kind, id }` hints only (never titles, summaries or stories).
- **Approved answers come first.** Trigger words, small talk, and questions that may have an approved or declined answer get no note.
- **It can't stop an answer.** If the search fails on a question, the error is logged and the chat answers without a note (and `search_record` returns empty hints with an unavailable note).
- **Nothing leaves the process.** The search model runs on the CPU, with ONNX Runtime. It makes no network calls.
- **It doesn't write anything.** The model only compares texts. `RecordQueries`, the deterministic lookups behind every answer, never uses it.

## In a job match

For a [pasted job posting](job-match.md), the same passages and scores decide which projects come first. A line such as "C# and identity and access management" finds every project that shows C#, and the search puts the one about sign-in ahead of newer ones.

It only changes the order. Every project is there because it shows a skill that the line names, and one that shows more of those skills still goes first. When the search is off or fails, the newest go first. A posting of 60 lines takes about half a second on a quarter of a CPU.

## Turning it on or off

`Chat:Search:ModelPath` (chat API) and `Mcp:Search:ModelPath` (MCP server) point to the folder that holds the model. Without the setting, the search is off. The chat, job match and MCP lookups still work.

- **Container images:** the chat API and MCP server images hold the model at `/search-model`. In the chat API image, search is on by default (`Chat__Search__ModelPath=/search-model`); set it to an empty value to turn it off. In the MCP server image, search is off by default (zero startup or memory cost); set `Mcp__Search__ModelPath=/search-model` to turn on `search_record`.
- **Running from source:** the search is off in both hosts. To turn it on, get the model (22 MB) and point the setting at it:

  ```
  scripts/get-search-model.sh
  Chat__Search__ModelPath="$PWD/search-model" dotnet run --project src/OnRecord.ChatApi
  Mcp__Search__ModelPath="$PWD/search-model" dotnet run --project src/OnRecord.McpServer
  ```

If the folder is set but the model doesn't load, the server stops at startup.

To run the live evals the way the site runs, add `--search-model <folder>` (see [evaluation.md](evaluation.md)). To run the tests that need the real model, set `ONRECORD_TEST_SEARCH_MODEL` to the folder.

## What it costs to run

Measured in the container image, limited to a quarter of a CPU and 512 MB, with a record of about 200 passages:

| | Without search | With search |
| --- | --- | --- |
| Time to start | 4 s | 11.5 s |
| Memory after a dozen questions | 69 MB | 136 MB |
| Added time per question | | about 16 ms |

The start is longer because the whole record is read once. A host that scales to zero pays that on every cold start.

## The numbers behind it

The 80/20 split, the cutoff and the 65% rule were fitted to this model, on made-up questions ([#134](https://github.com/philhutch/OnRecord/issues/134)). Another model needs its own values, so changing the model means changing `RecordSearch` and testing again.

The model reads English. It can miss, and it can suggest something unrelated: the chat model is told both.

## The model file

`scripts/get-search-model.sh` pins the version and checks the SHA-256 of both files. The file is the INT8 version of all-MiniLM-L6-v2 converted to ONNX by [Xenova](https://huggingface.co/Xenova/all-MiniLM-L6-v2). The model is licensed under Apache 2.0, and the image has a copy of the license next to it.
