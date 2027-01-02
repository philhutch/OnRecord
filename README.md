# OnRecord

An engine for a personal career site that answers questions about you: a chatbot for visitors and an MCP server for recruiters' AI tools. It only ever answers from what you have put **on the record**, a folder of reviewed facts, and says plainly when something isn't there.

> **Status:** early, but working end to end. Releases are versioned from `v0.1.0`; while on 0.x, a breaking change bumps the minor version. See [docs/releases.md](docs/releases.md).

![The chat-first landing page, shown with the made-up example person](docs/design/web-front-end/chat-first-landing-desktop.png)

*Design mockup of the landing page, using the made-up person in [`examples/jordan-sample`](examples/jordan-sample).*

**What you get**

- **A knowledge format.** YAML and Markdown files for your profile, roles, projects, skills, approved FAQ answers and the topics you'd rather not discuss. The engine validates references, dates and duplicates when it loads the folder.
- **An MCP server** that lets a recruiter's AI tool look things up about you, such as matching a job's requirements to the projects that show them.
- **A chat API** for website visitors. A language model words each answer, but it can only use the same lookups. Before a generated answer goes out, the engine checks that the model ran the required lookups, and compares the answer's words with your projects to catch one that wasn't looked up. It doesn't check every detail, so an answer can still be wrong. Replies you approved word for word can go out as they are.
- **Answers in the visitor's language.** The chat drafts and checks each answer in the language of your record, then translates the checked text. If translation fails, the visitor gets the answer in the record's language. The engine checks only that web and email addresses survived the translation, so the wording can still be wrong.
- **Job-posting matching.** Visitors can paste a whole job posting and see what is on record for each requirement, with matching words highlighted and supporting projects linked. Word matching needs no model; an optional AI step points to related and closest work, quoted word for word from the record. See [docs/job-match.md](docs/job-match.md).
- **A local AI search** (optional) that helps the chat find work a visitor describes in other words. It runs inside the chat API, and optionally the MCP server, and only suggests where to look: it never answers. See [docs/search.md](docs/search.md).
- **A static site builder** for the landing page with the chat, a resume page and an overview card, all from the same folder.

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). In development, the MCP server and chat API use the made-up example person by default; the site builder takes `--knowledge <folder> --out <folder>`.

```
git clone https://github.com/philhutch/OnRecord.git
cd OnRecord
dotnet test OnRecord.slnx                      # build and run the tests
dotnet run --project src/OnRecord.McpServer    # MCP server on http://localhost:5080/mcp, no API key needed
```

The chat API needs a model API key; see [Chat API](#chat-api), or [Containers](#containers) to run both hosts with Docker. To use your own facts, follow [Write your knowledge folder](docs/writing-your-knowledge-folder.md). It starts with privacy, because everything in the folder can reach the public.

## How it fits together

![A knowledge folder is loaded and validated, and the MCP server, chat API and site builder all use the same deterministic lookups](docs/diagrams/how-it-fits-together.svg)

| Project | Role |
| --- | --- |
| `OnRecord.Domain` | The knowledge model (profile, roles, projects, skills, FAQ, disclosure policy) and its validation. No dependencies. |
| `OnRecord.Application` | Ports (`IKnowledgeStore`, `IChatModel`, `ITextEmbedder`, `IUsageGuard`, `IConversationLog`, `IConversationReader`), `RecordQueries`: deterministic lookups that back every tool, `RecordToolbox`: the lookups (and optional `search_record`) as model tools, `RecordSearch`: the optional local search that suggests where to look, `AnswerVisitorQuestion`: the chatbot's tool loop, and `MatchJobPosting`: what is on record for each requirement of a pasted job posting. |
| `OnRecord.Infrastructure` | Adapters. `FileKnowledgeStore` reads and validates a knowledge folder. `AnthropicChatModel` calls Claude through the official Anthropic SDK; `ChatClientChatModel` adapts any `Microsoft.Extensions.AI` `IChatClient`. Usage limits and the conversation log are kept in a SQLite file by default (`SqliteUsageGuard`, `SqliteConversationLog`), or in memory for tests. |
| `OnRecord.Infrastructure.AzureIdentity` | Optional adapter: signs in to the Claude API with an Azure managed identity instead of an API key (`azure-managed-identity` token source). |
| `OnRecord.Infrastructure.LocalSearch` | Optional adapter: runs a small embedding model in the chat API or MCP server, so models can find work described in other words (`MiniLmEmbedder`). See [docs/search.md](docs/search.md). |
| `OnRecord.Infrastructure.AzureTables` | Optional adapter: usage limits and the conversation log in Azure Table Storage, for hosts that run several instances. Nothing else depends on Azure. |
| `OnRecord.McpServer` | Host. Serves the lookups as MCP tools over Streamable HTTP at `/mcp`. |
| `OnRecord.ChatApi` | Host. Answers visitors' questions at `POST /chat`, and matches a pasted job posting at `POST /match`. |
| `OnRecord.SiteBuilder` | Host. A command line that builds the static site from a knowledge folder: the chat-first landing page with the reference chat front end, the resume page and the overview card (`SiteRenderer` and `StaticSiteBuilder` in Infrastructure). See [docs/static-site.md](docs/static-site.md) and [docs/chat-front-end.md](docs/chat-front-end.md). |
| `OnRecord.Evals` | Host. A command line that checks a knowledge folder against a suite of normal, tricky and hostile questions and job postings (`RecordEvaluator`, `LiveEvaluator` and `PostingEvaluator` in Application). See [Checking your knowledge folder](#checking-your-knowledge-folder). |
| `OnRecord.ChatLog` | The private page where the owner of a site reads the chat log, behind a sign-in ([docs/chat-log-page.md](docs/chat-log-page.md)). Optional. |
| `OnRecord.SitePreview` | Dev-only host. Builds the static site at startup and serves it, for a local preview with the chat pointed at a running chat API. Never deployed. |
| `OnRecord.ServiceDefaults` | Shared host wiring: vendor-neutral OpenTelemetry (OTLP by default, opt-in Azure Monitor), `/health` and `/alive` probes, and resilient HTTP client defaults. |
| `OnRecord.AppHost` | Optional dev-time .NET Aspire orchestrator. Launches `OnRecord.ChatApi`, `OnRecord.McpServer`, `OnRecord.ChatLog`, the `OnRecord.SitePreview` site preview and the Aspire dashboard together on F5 or `dotnet run`. |

![Clean Architecture layers: hosts, infrastructure, application and domain, with dependencies pointing inward](docs/diagrams/layers.svg)

*Dependencies point inward. The application layer defines the ports, and infrastructure implements them, so the model, storage or cloud can change without touching the core.*

`RecordQueries` provides `GetProfile`, `ListExperience`, `ListEducation`, `ListSkills`, `GetProject`, `FindEvidence(skill)`, `MatchRequirements(requirements)` and `CheckQuestion(question)`. `MatchRequirements` pairs each job requirement with the best projects that show it (three by default), lists each project once for all the requirements, gives every matched skill its own status, and reports "not on record" instead of guessing. `MatchLine(line)` finds the same skills for a [job match](#matching-a-job-posting), and also says where in the line each one is. `CheckQuestion` runs before the bot answers: it returns the approved FAQ answers and declined topics whose keywords appear in the question as whole words and phrases, approved answers first. They are candidates: the bot confirms one fits what was asked before giving its reply word for word. `GetProject` matches title words in any order, so "order migration" finds "Live migration of the order platform to Azure SQL". `ListSkills` lists every skill by category with its aliases, how many projects show it and its note, so a caller can use the record's own wording before asking `FindEvidence` about a skill.

## MCP server

The server loads one knowledge folder at startup and stops if the folder doesn't validate. It has nine read-only lookup tools: `get_profile`, `get_overview`, `list_experience`, `list_education`, `list_skills`, `get_project`, `find_evidence`, `match_requirements` and `check_question` — plus an optional tenth read-only tool, `search_record`, when `Mcp:Search:ModelPath` is configured (see [docs/search.md](docs/search.md)). When a client connects, it gets instructions built from the folder's policy: answer only from the tools, the reply to give when something isn't on record, the topics to decline, and how to answer someone who writes in another language than the record's. Answers are compact JSON with no repeated fields, since every byte costs the calling AI tokens. It keeps no sessions (stateless HTTP), so it can run on any host that runs ASP.NET Core.

Run it against the example person:

```
dotnet run --project src/OnRecord.McpServer
```

It listens on `http://localhost:5080/mcp`. Try it with the MCP Inspector (`npx @modelcontextprotocol/inspector`), or add it to an MCP client as a Streamable HTTP server. To serve another folder, set `Knowledge__Path`:

```
Knowledge__Path=/path/to/knowledge dotnet run --project src/OnRecord.McpServer
```

To show your site's visitors how to connect their own AI tool to it, give the site builder the server's public address with `--mcp-url` ([docs/web-front-end.md](docs/web-front-end.md#connect-via-mcp)).

A relative `Knowledge__Path` is resolved from the server project's folder (`src/OnRecord.McpServer`), not from the shell's working directory; use an absolute path when running from elsewhere.

Settings (in `appsettings.json`, or environment variables such as `Mcp__RateLimits__PerClientPerMinute`):

| Setting | Default | What it does |
| --- | --- | --- |
| `Mcp:MaxRequirements` | 20 | Most requirements a single `match_requirements` call may take. |
| `Mcp:Search:ModelPath` | (none) | Optional folder with the local search model; enables the read-only `search_record` hint tool. Off by default (zero startup or memory cost). See [docs/search.md](docs/search.md). |
| `Mcp:AllowedOrigins` | (none) | Origins allowed to call `/mcp` from a browser (CORS and `Origin` header check), or `*` to allow any valid `http(s)` origin. Requests to `/mcp` with an unlisted or invalid `Origin` header get `403`. |
| `Mcp:Proxy:TrustedProxies` | (none) | Addresses or CIDR ranges of the proxies in front of the server. Only they may set the client's address. |
| `Mcp:Proxy:ForwardedForHeader` | `X-Forwarded-For` | The header that carries the client's address, for an edge service that sends its own. |
| `Mcp:Proxy:ForwardLimit` | 1 | How many proxies sit in front of the server. |
| `Mcp:RateLimits:PerClientPerMinute` | 120 | Requests per client per minute on `/mcp` (0 for none). |
| `Mcp:RateLimits:AllClientsPerMinute` | 600 | Requests from everyone together per minute on `/mcp` (0 for none). |
| `Mcp:RateLimits:MaxConcurrent` | 32 | Requests handled at once on `/mcp` (0 for none). |

All settings are checked at startup: a bad limit, proxy address or cap stops the server before it takes requests. Behind a reverse proxy, set `Mcp:Proxy:TrustedProxies` (see [docs/hosting.md](docs/hosting.md#behind-a-proxy)) so clients don't all share one rate limit.

## Chat API

The chat API answers a website visitor's questions. A language model words each answer, but it can only call the same lookups the MCP server offers, and its instructions (built from the folder's policy) tell it to answer only from them, to call `check_question` first, and to say plainly when something isn't on record. The engine also enforces the first two. It runs the same check on the visitor's own words, and an answer only reaches the visitor if the model's `check_question` calls returned every candidate those words trigger (so a paraphrase can't drop a keyword) and either another lookup found something or the answer is one of the candidates' replies word for word. A lookup that comes back empty, such as an unknown project, backs no claim. An approved FAQ answer or declined-topic reply given word for word always passes, since the owner wrote it. Anything else gets the policy's "not on record" reply. The engine also compares the answer's words with the words each project uses, including any words the answer repeats from the visitor's question. When an answer describes a project that no lookup returned, the draft goes back to the model once, with the id of the project to look up; if the next answer still isn't backed, the visitor gets the "not on record" reply. The same happens when a sentence names one project but its words come from another that a lookup returned. What a sentence says didn't happen is left out of that comparison. (This compares words, not meaning. A claim reworded so that it shares almost no words with its project can still get through after a lookup of another one, without a link to it, and so can a wrong detail added to an answer about the right project. The optional [second look](#second-look) is for those.) Tool names and descriptions are shared with the MCP server (`RecordToolText`), so a model sees the same wording through either host. When a skill isn't on record but something close is, the instructions of both hosts tell the model to lead with that work, name it as what it is, and never imply the person used the product asked about (`RelatedWorkText`).

![How a question is answered: human check, chat API with a local AI search that suggests where to look, model, lookup tools over the knowledge folder, then the evidence gate decides between the answer and the not-on-record reply](docs/diagrams/how-a-question-is-answered.svg)

For each question, `AnswerVisitorQuestion`:

1. rejects a blank or over-long question, and stops when the conversation or the usage guard has reached a limit;
2. takes questions in one conversation one at a time, so overlapping follow-ups each see the other's turn;
3. answers small talk ("hi", "thanks", "bye") with the policy's approved reply when the whole message is one of its phrases, logs it and stops there: no model call, so it doesn't count against the question limits and works when the model is down;
4. sends the instructions, the last few turns and the question to the model with the lookup tools (and, when the [local search](docs/search.md) is on, a note that suggests which lookups to make), reserving tokens against the daily budget before every model call and settling them with the real usage after;
5. runs every tool call against `RecordQueries` and sends all the results back in one message, up to `MaxToolRounds` model calls (after that, if the provider declines, or if the answer isn't backed by what the lookups returned, the bot gives the policy's "not on record" reply; an answer cut off by the output limit is replaced by `TooLongAnswer`);
6. splits follow-up suggestions (lines starting `>>`) from the answer;
7. when the [second look](#second-look) is on, has the model read the checked answer beside the lookup results in a separate call, and sends a wrong one back;
8. when the visitor writes in another language than the record's, has the model translate the checked answer and the suggestions in a separate call that sees neither the question nor the conversation; web and email addresses must come back unchanged, or the visitor gets the answer in the record's language;
9. logs the question, answer and tool names under a random conversation id, with email addresses and phone numbers masked.

`POST /chat` takes `{ "message": "...", "conversationId": "..." }` (leave the id out for the first question; the first question may also carry an optional `"source"` link tag, kept only when it is listed in `Chat:SourceTags`, see [docs/hosting.md](docs/hosting.md#where-chats-come-from-link-source-tags)) and returns `{ "conversationId", "answer", "suggestions", "outcome", "sources", "language" }`. `language` is the BCP-47 tag of `answer` (the record's language, or the visitor's language when translated) so a front end can set `lang` and `dir`. `outcome` is `Answered`, `SmallTalk` (an approved small-talk reply; a front end shows its starter questions after it), `Rejected`, `LimitReached` or `Unavailable`. `sources` lists the resume roles and projects behind an answer, best first, as `{ "kind": "project" | "role", "title", "anchor" }`; a front end links each to `resume/#{anchor}`. It is empty for anything not answered from the record (small talk, approved FAQ replies, declined topics, "not on record", limits and errors). The status is 200 when answered (including small talk), 400 for a blank or too-long question, 429 when a limit is reached and 503 when the model can't be reached.

Run it against the example person (it needs a Claude API key: `ant auth login`, or set `ANTHROPIC_API_KEY`):

```
Chat__Model__Model=claude-opus-5-5 dotnet run --project src/OnRecord.ChatApi
curl -s localhost:5081/chat -H 'Content-Type: application/json' -d '{"message":"Has Jordan worked with Azure SQL?"}'
```

`dotnet run` uses the Development settings, which turn the human check off. Outside Development, `POST /chat` needs a session token from a solved puzzle first; the reference front end handles that by itself ([docs/hosting.md](docs/hosting.md#human-check)).

In the Development environment (the default when you run it from Visual Studio or with `dotnet run`), the API also serves a Swagger page at http://localhost:5081/swagger (which Visual Studio opens automatically on F5). Open `POST /chat`, choose **Try it out**, edit the question and choose **Execute** — or send requests directly from [src/OnRecord.ChatApi/OnRecord.ChatApi.http](src/OnRecord.ChatApi/OnRecord.ChatApi.http). To ask a follow-up, add the `conversationId` from the reply to the next request. The page and its OpenAPI document (`/openapi/v1.json`) are not served in Production.

For Visual Studio, both hosts are wired for User Secrets (**Manage User Secrets** or `dotnet user-secrets`). `OnRecord.ChatApi` stops at startup until `Chat:Model:Model` is set, so put `Chat:Model:Model` (and optionally `Chat:Model:ApiKey` and a local `Knowledge:Path`) in User Secrets before pressing F5. Both projects' `appsettings.Development.json` already point at `examples/jordan-sample`; if you override `Knowledge:Path` in User Secrets, use the `(Sample)` launch profile (`OnRecord.ChatApi (Sample)` or `OnRecord.McpServer (Sample)`) to switch back to the example person without editing your secrets.

Settings (in `appsettings.json`, or environment variables such as `Chat__Limits__DailyTokenBudget`):

| Setting | Default | What it does |
| --- | --- | --- |
| `Chat:Model:Provider` | `anthropic` | Model adapter: `anthropic` (native `AnthropicChatModel`), `anthropic-meai` (Anthropic SDK via `Microsoft.Extensions.AI` `IChatClient` with `gen_ai.*` telemetry — preserves Claude prompt caching and `Chat:Model:Effort`), or `gemini` (Google AI Studio Gemini via `Google.GenAI` and `Microsoft.Extensions.AI` `IChatClient`). |
| `Chat:Model:Model` | (required) | Model id for the chosen provider (for example a current Claude model id or Gemini Flash model id). Pick one that fits your budget. |
| `Chat:Model:ApiKey` | `ANTHROPIC_API_KEY` or `GEMINI_API_KEY` | API key, if not taken from the environment (`ANTHROPIC_API_KEY` for Anthropic, `GEMINI_API_KEY` / `GOOGLE_API_KEY` for Gemini). Keep it in a secret store, never in the repository. |
| `Chat:Model:Auth` | `apikey` | How the Anthropic providers sign in: `apikey`, or `workload-identity` (no stored key; an Azure managed identity or a token file). See [Model authentication](docs/hosting.md#model-authentication). |
| `Chat:Model:MaxOutputTokens` | 4096 | Most tokens in one model reply, including any thinking it does first. |
| `Chat:Model:Effort` | model default | Optional Claude effort level (`anthropic` / `anthropic-meai` only): `low`, `medium`, `high`, `xhigh` or `max`. `low` usually suits short chat answers. |
| `Chat:Search:ModelPath` | (none; set in the container image) | The folder with the local search model, which helps the chat find work described in other words, and puts the projects closest to a job requirement first. Empty turns the search off. See [docs/search.md](docs/search.md). |
| `Chat:Limits:QuestionsPerClientPerHour` | 30 | Per-visitor limit. Visitors are told apart by an HMAC of their address (see `Chat:ClientKeySecret`). |
| `Chat:Limits:PostingsPerClientPerHour` | 20 | Per-visitor limit for job postings, counted apart from questions. |
| `Chat:Limits:DailyTokenBudget` | 1,000,000 | Site-wide model tokens per UTC day (0 for no cap). Every model call first reserves an upper bound: one input token per UTF-8 byte (a byte-level tokenizer never needs more), a fixed allowance for the provider's framing, and the full `MaxOutputTokens`, which includes reasoning. The reservation is then settled to the real usage. Open reservations count, also across UTC midnight, and a call counts against the day it reserved on, so the cap holds across rounds, concurrent questions and the day change. The bound is several times typical usage, so set the budget with headroom. Cache reads count as full input tokens here, so the cap is in tokens, not dollars. Job postings can't use the last quarter of the budget, so the chat always keeps that. |
| `Chat:Limits:ReservationTimeoutMinutes` | 10 | In the SQLite or Table Storage store, when a reservation that was never settled (its server stopped mid-call) is closed and charged in full. A late settlement corrects it to real usage. Keep it longer than the slowest model call. |
| `Chat:Log:RetentionDays` | 90 | How long conversations are kept, counted from their first question. |
| `Chat:Store:Provider` | `sqlite` | Where limits and the log are kept: `sqlite` (a file, survives restarts), `memory` (lost on restart) or `azure-tables` (Azure Table Storage, shared by several instances). See [docs/hosting.md](docs/hosting.md). |
| `Chat:Store:Sqlite:Path` | `data/onrecord.db` | The SQLite file, relative to the host's folder. Put it on a persistent disk (a container volume). |
| `Chat:Store:AzureTables:ConnectionString` | (none) | Storage connection string for `azure-tables`. Keep it in a secret store. |
| `Chat:Store:AzureTables:ServiceUri` | (none) | Table endpoint for `azure-tables` with a managed identity, instead of a connection string. |
| `Chat:Store:AzureTables:TablePrefix` | `OnRecord` | Start of the table names (`OnRecordUsage`, `OnRecordConversations`). |
| `Chat:Store:CleanupIntervalHours` | 6 | How often the server deletes expired conversations and idle limit rows (0 turns the timer off; run `--cleanup` as a scheduled job instead). |
| `Chat:ClientKeySecret` | (random per start) | At least 32 characters. With it set, a visitor keeps the same limit key across restarts and instances; without it, per-visitor limits start over on every restart. Keep it in a secret store. |
| `Chat:MaxQuestionLength` | 1000 | Longest question, in characters. |
| `Chat:MaxToolRounds` | 8 | Most model calls per question. A question that needs more lookups (a miss, or a similar skill) can take six or seven. The [second look](#second-look) and a translation come on top. |
| `Chat:MaxTurnsPerConversation` | 20 | Most questions and job postings in one conversation. |
| `Chat:TooLongAnswer` | (a short apology) | The reply when an answer hits `MaxOutputTokens`. |
| `Chat:HistoryTurns` | 6 | Earlier turns sent to the model as context. |
| `Chat:MaxSuggestions` | 3 | Most follow-up questions suggested with an answer (0 for none). |
| `Chat:MaxSources` | 4 | Most sources (resume roles and projects) returned with an answer (0 for none). |
| `Chat:SecondLook` | false | Has a separate model call read each answer from the record before it is shown. See [Second look](#second-look). |
| `Chat:Match:MaxPostingLength` | 8000 | Longest job posting, in characters. |
| `Chat:Match:MaxRequirements` | 60 | Most requirement lines in one job posting. |
| `Chat:Match:RelatedWork:Enabled` | false | Lets the chat model point to work on record that is related to a posting's lines. Turn it on once your own [job postings in the evaluation suite](docs/evaluation.md#job-postings) pass and you have read the picks, and build the pages with `--related-work`. |
| `Chat:Match:RelatedWork:TimeLimitSeconds` | 20 | How long a posting may take, from when the server gets it. Then the visitor gets what is there, and the lines that the model didn't get to say so. |
| `Chat:Match:RelatedWork:MaxOutputTokens` | 8000 | Most tokens in the model's answer to ten lines, including any thinking it does first. |
| `Chat:ExtraInstructions` | (none) | Your own style rules, added after the engine's rules. |
| `Chat:AllowedOrigins` | (none) | Origins allowed to call the chat API from a browser (CORS). |
| `Chat:HumanCheck:Provider` | `altcha` | Self-hosted proof-of-work check before any model call (`none` turns it off; Development turns it off). See [docs/hosting.md](docs/hosting.md#human-check). |
| `Chat:HumanCheck:Secret` | `Chat:ClientKeySecret`, else random | Signs puzzles and session tokens (32+ characters). Same value on every instance. |
| `Chat:HumanCheck:MaxNumber` | 100,000 | Puzzle size. |
| `Chat:HumanCheck:SessionMinutes` | 120 | How long a session token lasts. |
| `Chat:Proxy:TrustedProxies` | (none) | Addresses or CIDR ranges of the proxies in front of the API. Only they may set the visitor's address. (`Chat:TrustedProxies` still works.) |
| `Chat:Proxy:ForwardedForHeader` | `X-Forwarded-For` | The header that carries the visitor's address, for an edge service that sends its own. |
| `Chat:Proxy:ForwardLimit` | 1 | How many proxies sit in front of the API. |
| `Chat:RateLimits:PerClientPerMinute` | 10 | Requests per visitor per minute on the chat endpoints and `POST /match`, before the usage guard or model (0 for none). |
| `Chat:RateLimits:AllClientsPerMinute` | 300 | Requests from everyone together per minute (0 for none). |
| `Chat:RateLimits:MaxConcurrent` | 32 | Requests handled at once (0 for none). |

Behind a reverse proxy (a container platform's ingress, a gateway, an edge service), every request arrives from the proxy, so without `Chat:Proxy:TrustedProxies` all visitors share one limit. List only the proxies' own addresses: a header from anyone else is ignored. See [docs/hosting.md](docs/hosting.md#behind-a-proxy) for example settings.

All settings are checked at startup: a missing model id, an unknown effort level or a limit below its minimum stops the server before it takes questions.

Custom hosts can also wire `ChatClientChatModel` around any other `Microsoft.Extensions.AI` `IChatClient` (OpenAI, Azure OpenAI, Gemini, Ollama). Any provider backed by `IHttpClientFactory` should configure its own timeouts or opt out of `ServiceDefaults`'s 10s default attempt timeout so long model calls are not cut off.

Limits and the log are kept in a SQLite file by default, so they survive restarts; see [docs/hosting.md](docs/hosting.md) for the other stores and for running several instances. **What the log keeps.** For each turn: the time, the question and answer text, and the names of the tools called, under the random conversation id, for `Chat:Log:RetentionDays`. A job posting is a turn too, with the whole posting as the question and what was on record as the answer. Email addresses and phone numbers are masked as `[email]` and `[phone]` before saving. No address or client key is stored. Anything else a visitor types or pastes stays in the text, so a question like "I'm Sam from Contoso" identifies them, and a job posting can name a recruiter. Say so in the notice by the chat box. A host that needs more than this should add its own redaction in its `IConversationLog`.

One question or job posting at a time per conversation is enforced inside one process. Across instances, the Table Storage log never loses a turn (two appends can't take the same turn number), but two overlapping follow-ups may each miss the other's turn, so run the chat API as a single instance unless that is acceptable.

### Second look

The check that always runs compares words, so it can miss work that is credited to the wrong employer, or reworded until it shares almost no words with its project. Set `Chat:SecondLook` to `true` to have the model read the draft once more, in a separate call that gets the lookup results, the question and the draft. It looks for two things: work credited to a project, role or employer that the results show under another one, and a figure, date or detail that the results contradict. It works in any language and uses no word lists.

- **When it finds something,** the draft goes back to the model once, with the statements that look wrong. If the next answer still has one, the visitor gets the "not on record" reply.
- **It only holds answers back.** It is a model and can be wrong, so it never lets through an answer that the other checks turned down. It also doesn't ask whether the lookups returned the work at all: the check that always runs does that.
- **When the call fails,** takes longer than 10 seconds or doesn't fit in the token budget, the visitor gets the answer, because it passed the other checks. Only when the call fails on an answer that was sent back does the visitor get the "not on record" reply. The trace tag `onrecord.chat.second_look` says `passed`, `sent_back`, `corrected`, `rejected` or `unavailable`.
- **What it costs:** one more model call for each answer worded from the record, and about 1 to 2 seconds. An answer that is sent back takes about twice as long as usual. Approved replies, declined topics and small talk don't get one.

Try it on your own folder first, with `--second-look` in the [live evals](docs/evaluation.md).

### Matching a job posting

`POST /match` takes `{ "posting": "...", "conversationId": "..." }`, with the text of a whole job posting as a visitor pastes it, and shows what is on record for each requirement. That part calls no model, so it costs nothing, and works when the model is down or the daily token budget is spent.

```
curl -s localhost:5081/match -H 'Content-Type: application/json' -d '{"posting":"Requirements\n- 5+ years of C#\n- Azure SQL on Kubernetes\n- Kafka"}'
```

It returns `{ "conversationId", "outcome", "answer", "requirements", "skipped" }`. Each requirement has:

- `text`, in the posting's own words, and `niceToHave`;
- `matches`: every place in the text that names a skill on record (`start` and `length`, counted the way JavaScript counts characters), with that `skill`, its own `status` and its `note`;
- `sources`: every project that shows one of those skills, best first, as in `POST /chat`, with the `skills` it shows;
- `related`: the work that the chat model picked for the rest of the line, when `Chat:Match:RelatedWork` is on. Each has a `link` (`related`, or `closest` for something similar), the `skills`, one sentence from the record as `quote`, its `sources` and the skills' `notes`. The model only points: every word is copied from the record. The list is empty when the model found nothing, and null when it didn't look at the line.

A match says that a word is on record, never that the requirement is met. `skipped` holds the posting's other lines, so nothing disappears silently. `outcome` is `Matched`, `NoRequirements`, `Rejected` (blank, too long, only a link, or too many requirements), `LimitReached` or `Unavailable`. When there is no result, `answer` says what to tell the visitor.

The link `source`, the status codes, the request rate limits and the human check work as in `POST /chat`. The posting becomes a turn of the conversation, but none of its text goes to the model with a later question: only the names of the skills it matched. On the page, the visitor pastes the posting into a box and gets the result in the chat ([docs/chat-front-end.md](docs/chat-front-end.md#what-a-visitor-sees)). [docs/job-match.md](docs/job-match.md) has the plan, how a posting is read, and the reasons.

## Containers

`src/OnRecord.ChatApi/Dockerfile`, `src/OnRecord.McpServer/Dockerfile` and `src/OnRecord.ChatLog/Dockerfile` build images on the official .NET 10 ASP.NET runtime image, running as a non-root user. `compose.yaml` runs the chat API and the MCP server with the example person:

```
CHAT_MODEL=claude-opus-5-5 ANTHROPIC_API_KEY=<your key> docker compose up --build
```

See [docs/containers.md](docs/containers.md) for the knowledge folder, settings and secrets, storage, probes and the cleanup job, and [docs/hosting.md](docs/hosting.md) for stores, proxies, rate limits and the human check.

## Releases

Each [release](https://github.com/philhutch/OnRecord/releases) is built once and attaches everything a site needs to deploy it without compiling OnRecord: the self-contained `onrecord-site` and `onrecord-eval` tools for Linux x64, the images on GitHub Container Registry, and a `release-manifest.json` with the commit, checksums, image digests and any migration notes. Pin an exact version from your site's repository. See [docs/releases.md](docs/releases.md) for versioning, the manifest and how to upgrade.

## Local orchestration & observability (.NET Aspire, optional)

To run the hosts, plus a preview of the web site, together with a live traces, metrics and logs dashboard, launch `OnRecord.AppHost` (set it as the Startup Project in Visual Studio and press **F5**, or run it from the command line):

```
dotnet run --project src/OnRecord.AppHost
```

- **First-run parameters:** `knowledge-path` defaults to `examples/jordan-sample`. On the first run, the Aspire dashboard prompts for `chat-model` (for example, `claude-opus-5-5`) and `anthropic-api-key` (masked as a secret) and saves them to `OnRecord.AppHost`'s User Secrets. (Standalone `OnRecord.ChatApi` continues reading its own User Secrets or `ANTHROPIC_API_KEY` / `GEMINI_API_KEY` directly.) Launch profiles: `https (Sample)` switches back to `examples/jordan-sample` and default site templates without editing User Secrets; `https (MEAI)` runs Claude through `Microsoft.Extensions.AI` (`anthropic-meai`) with `gen_ai.*` traces and metrics; `https (Gemini)` runs Google AI Studio Gemini (`gemini`) using its own `gemini-model` (for example a current Gemini Flash model id) and `gemini-api-key` User Secrets so you can switch between Claude and Gemini without overwriting keys; `http` runs without a local HTTPS dev certificate.
- **Observability & health probes:** Both hosts call `AddServiceDefaults()` and `MapDefaultEndpoints()`, exposing plain-text readiness (`/health`) and liveness (`/alive`) probes suitable for container orchestrators, and emitting custom `System.Diagnostics` spans and metrics (`chat.ask`, `chat.model_call`, `chat.tool_call`, `job.match`, `mcp.tool_call`, token counts and durations) alongside standard `gen_ai.*` telemetry when using an `IChatClient` pipeline (`UseOpenTelemetry` with `EnableSensitiveData = false`). Telemetry contains operational metadata only — never visitor questions, job postings, answers, tool arguments, IP addresses or client keys. Export uses standard OTLP whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set (the local Aspire dashboard or any OTLP collector) and opts into Azure Monitor only when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set (add `APPLICATIONINSIGHTS_AUTHENTICATION_STRING=Authorization=AAD;ClientId=<client id>` to send with a managed identity when the resource has local authentication off; see [docs/containers.md](docs/containers.md)).
- **Site preview:** the `site-preview` resource (`OnRecord.SitePreview`, dev only) builds the landing page, chat and resume page from `knowledge-path` at startup, points the chat at `chat-api` and adds its origin to `chat-api`'s `Chat:AllowedOrigins`. Open **Site preview** in the dashboard; restart the resource to pick up knowledge edits. To preview a site's own templates and `site.css`, set the optional `site-templates` parameter (for example `dotnet user-secrets set Parameters:site-templates <folder> --project src/OnRecord.AppHost`). See [docs/chat-front-end.md](docs/chat-front-end.md).
- **Chat log:** the `chat-log` resource (`OnRecord.ChatLog`) shows the questions you asked in the site preview. On your own computer it signs you in as a made-up local user, with nothing to set up ([docs/chat-log-page.md](docs/chat-log-page.md#running-it-locally)).
- **Zero runtime lock-in:** `OnRecord.AppHost` is dev-time orchestration only and requires no Docker or cloud services. Both `OnRecord.ChatApi` and `OnRecord.McpServer` continue to run standalone (`dotnet run` or plain container images) with ordinary environment variables and User Secrets.

## Your own knowledge

**Privacy first: treat every word in your knowledge folder as public**, and leave out anything you wouldn't print on your website, about you or anyone else. Keep the folder in a separate, private repository. This one stays free of personal data.

[Write your knowledge folder](docs/writing-your-knowledge-folder.md) takes you through it step by step: what to leave out, gathering facts, writing the files, and checking them before you publish. The reference for every field is [docs/knowledge-format.md](docs/knowledge-format.md), and [examples/jordan-sample](examples/jordan-sample) is a complete, made-up example.

## Checking your knowledge folder

The eval harness runs a suite of questions against a knowledge folder in two tiers. Tier 1 checks where each question goes (small talk, a trigger word, an approved answer, a declined topic or the record) and what the skill, project and job-match lookups find. It needs no model, so run it on every change; this repository's tests run it on the example suite. Tier 2 (`--live`) asks the same questions through the chat use case with a real model, checks the answers and prints the tool calls and tokens each one used. It also shows the model the job postings in the suite, and checks what it finds related. It spends credits, so run it before launch and after a knowledge or prompt change.

```
dotnet run --project src/OnRecord.Evals -- --knowledge examples/jordan-sample --suite examples/evals/jordan-sample.yaml
ANTHROPIC_API_KEY=... dotnet run --project src/OnRecord.Evals -- --knowledge examples/jordan-sample \
  --suite examples/evals/jordan-sample.yaml --live --model claude-opus-5-5
```

The suite format, every check and how to write your own are in [docs/evaluation.md](docs/evaluation.md). The **Live eval** workflow runs tier 2 on the example by hand from the Actions tab.

## Web front end

The visitor-facing site (chat-first landing, overview card, resume page, contact form) is designed in [docs/web-front-end.md](docs/web-front-end.md), with mockups and the reasons behind each choice. Its look (colours, spacing, shared pieces, motion and accessibility) is in the [design and style guide](docs/design.md). The reference chat front end that the build step writes, its settings and its hooks are in [docs/chat-front-end.md](docs/chat-front-end.md). Work is tracked in [#31](https://github.com/philhutch/OnRecord/issues/31). A private page where the owner reads the chat log is proposed in [docs/chat-log-page.md](docs/chat-log-page.md).

## Development

```
dotnet test OnRecord.slnx
git config core.hooksPath .githooks      # once per clone: privacy check before each commit
```

The privacy check blocks commits that contain keys or any term from `.privacy/denylist.txt` (git-ignored) or the `PRIVACY_DENYLIST` CI secret.

## Contributing and security

Issues and pull requests are welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md) for setup and the pull request flow; the full rules for people and AI assistants alike are in [AGENTS.md](AGENTS.md), above all that examples stay made up and no real person's data goes in. Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md). Report security problems privately, as described in [SECURITY.md](SECURITY.md), not in a public issue.

## License

[MIT](LICENSE)
