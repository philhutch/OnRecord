# Hosting the chat API

OnRecord runs anywhere .NET runs: a single server, a container platform, or a cloud service. Nothing in it needs a particular cloud. This page covers what to decide when you host the chat API yourself. The examples use the made-up person in `examples/jordan-sample`.

> **Globalization (ICU):** Default English records (`language: en`) work even in .NET invariant globalization mode, but non-English `profile.language` values and cross-language chat translation rely on ICU (`CultureInfo`). The repo's container images use the standard `aspnet:10.0` base with ICU included; avoid setting `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` on hosts that serve cross-language visitors.

## Where limits and the log are kept

The chat API keeps two kinds of state: the usage limits (each visitor's questions and job postings in the last hour, and the site-wide daily token budget) and the conversation log. Pick a store with `Chat:Store:Provider`.

| Store | Setting | Survives a restart | Several instances | Needs |
| --- | --- | --- | --- | --- |
| SQLite (default) | `sqlite` | Yes, if the file is on a persistent disk | Only processes on the same machine | Nothing |
| Memory | `memory` | No | No | Nothing |
| Azure Table Storage | `azure-tables` | Yes | Yes | A storage account (or Azurite locally) |

Used human-check puzzles are kept in the same store until they expire, so a solution can't be replayed (see [Human check](#human-check)).

**SQLite** is the default because it needs no service: the file lives at `Chat:Store:Sqlite:Path` (`data/onrecord.db` under the host's folder). In a container, mount a volume there, or the file goes when the container does. Don't put it on a network file share: SQLite's locking isn't reliable there. Every check, reservation and settlement is one write transaction, so concurrent requests can't overspend the budget.

**Memory** is for tests and quick local runs. Everything resets when the process stops.

**Azure Table Storage** is an optional adapter (`OnRecord.Infrastructure.AzureTables`) for hosts that run several instances or scale to zero. Set either a connection string or a service endpoint with a managed identity:

```
Chat__Store__Provider=azure-tables
Chat__Store__AzureTables__ConnectionString=UseDevelopmentStorage=true   # Azurite, for local runs
# or
Chat__Store__AzureTables__ServiceUri=https://<account>.table.core.windows.net
```

It creates two tables, `{prefix}Usage` and `{prefix}Conversations` (`Chat:Store:AzureTables:TablePrefix`, default `OnRecord`). The daily budget is one entity; each change is written only if nobody else wrote it since it was read (`If-Match` with the entity's ETag), and a write that lost the race reads again and retries. A write can also go through while its reply is lost, so the retry is refused as a conflict and the change is applied again; every reservation, settlement and question carries an id, so applying it again counts it once. Each conversation is one partition with one entity per turn. Text longer than 30,000 characters is cut, because Table Storage holds at most 32K characters in one property.

Another store (Postgres, Redis, Cosmos DB) is one class each for `IUsageGuard` and `IConversationLog`. The shared rules for the budget live in `BudgetLedger` and `QuestionWindow`, so a new adapter only has to load, change and save them atomically.

### Reservations that are never settled

Every model call reserves tokens before it starts and settles them when it ends. If a server stops in the middle, nobody settles its reservation. After `Chat:Limits:ReservationTimeoutMinutes` (10 by default) the SQLite and Table Storage stores close the reservation and charge it in full to the day it was made, because the provider may well have billed the call. So an abandoned call can make the budget count too much, never too little. If the call was only slow and settles later the same day, its charge is corrected to the real usage rather than added to it. A reservation from before midnight that expires after midnight is charged to the day before, like any call that started then.

Keep the timeout longer than the slowest model call, so a slow call isn't counted at its full reservation while it is still running.

### Retention and cleanup

Conversations are kept for `Chat:Log:RetentionDays` (90), counted from the first question or job posting. Neither SQLite nor Table Storage deletes rows by itself, so:

- an expired conversation is hidden as soon as it expires, and
- the server deletes expired conversations, and limit rows for visitors who haven't asked in the last hour, when it starts and every `Chat:Store:CleanupIntervalHours` (6).

A host that scales to zero may never stay up long enough for the timer. Run the same cleanup as a scheduled job instead (a cron job, a Kubernetes CronJob or a container platform's scheduled job), with the same settings as the API:

```
dotnet OnRecord.ChatApi.dll --cleanup
```

It deletes what has expired and exits.

### What the stores hold about visitors

The conversation log holds the question and answer text (emails and phone numbers masked), the tools called, the kind of answer (from the record, approved, declined, small talk or not on record) and the times. A job posting is kept the same way, with its result as the answer and the names of the skills it matched. All of it is under a random conversation id, together with the link source tag when the chat started from a tagged link (see below). It holds no address, no client key, no referrer and no user agent. To read it in a browser, behind a sign-in, run the [chat log page](chat-log-page.md).

The limit store holds, for up to an hour after a visitor's last question or job posting, an opaque key for that visitor and the times of both. The key is an HMAC of their address. Set `Chat:ClientKeySecret` (at least 32 random characters, kept in a secret store) so the key stays the same across restarts and instances; otherwise a new secret is made each time the server starts, and per-visitor limits start over with it. The daily budget is not affected either way.

### Where chats come from (link source tags)

An owner who shares the chat page in a few places can tell which one starts conversations, without an analytics service, cookies or a third-party script. Give each place its own link with a short `from` tag, and list the tags in the API settings:

```json
"Chat": { "SourceTags": ["newsletter", "business-card"] }
```

Jordan's newsletter then links to `https://jordan-sample.example/ask?from=newsletter`, and the QR code on the business card to `?from=business-card`.

- The reference front end reads `from` from the page address once and sends it as `source` with the first question of a chat ([chat-front-end.md](chat-front-end.md#link-source-tag)). Nothing else about the visit is sent to the API, not even the page address in a `Referer` header.
- A chat can also start with a job posting, so `POST /match` takes `source` in the same way.
- The API keeps the tag with the conversation only when it is in `Chat:SourceTags`; anything else is dropped, never stored. A tag is 1 to 24 lowercase letters, digits or hyphens (`^[a-z0-9-]{1,24}$`; upper case is folded), and the API refuses to start if a listed tag isn't. With no tags listed (the default), nothing is kept.
- Stores that implement `IConversationLog` keep it through the `AppendAsync` overload that takes a `SourceTag`. A store written before tags existed keeps working: the interface's default for that overload logs the turn and drops the tag.
- It is stored once per conversation, from its first question or job posting, and never changes after that. It lives inside the same anonymous log, under the same retention, and is deleted with the conversation.
- The chat notice already says questions are kept; an owner who uses tags may add "and which link you came from" to their notice.

**Limits:** only visits with at least one question or job posting are counted. A visitor who opens the page and leaves, or whose first question is stopped by a limit, isn't in the log at all. Anyone can type a listed tag into the address, so the counts are a guide, not proof.

#### Counting chats by source

Both queries count conversations that started in the last 90 days; change `90` to match `Chat:Log:RetentionDays` or to look at a shorter window. Without the date filter they would also count expired conversations still waiting for the cleanup job. Chats with no tag show as `(none)`.

SQLite (on the machine or volume that holds `Chat:Store:Sqlite:Path`; `started_at` is in .NET ticks):

```
sqlite3 data/onrecord.db "SELECT COALESCE(source, '(none)') AS source, COUNT(*) AS chats FROM conversations
  WHERE started_at >= (CAST(strftime('%s', 'now', '-90 days') AS INTEGER) + 62135596800) * 10000000
  GROUP BY 1 ORDER BY 2 DESC, 1"
```

Azure Table Storage keeps the tag as `Source` on the first turn of each conversation (row key `000001`) in the `{TablePrefix}Conversations` table. A query returns at most 1,000 rows a page, so this Bash script (it runs in Azure Cloud Shell, and needs the Azure CLI and `jq`) follows the continuation marker until the last page, then counts. If any page fails, it prints no partial counts. Sign in with a role that can read table data, such as Storage Table Data Reader:

```bash
account=<storage account>
cutoff=$(date -u -d '90 days ago' +%Y-%m-%dT%H:%M:%SZ)
marker=()
tags=$(while :; do
  page=$(az storage entity query --auth-mode login --account-name "$account" --table-name OnRecordConversations \
    --filter "RowKey eq '000001' and StartedAt ge datetime'$cutoff'" \
    --select Source --num-results 1000 "${marker[@]}" -o json) || exit 1
  jq -r '.items[] | .Source // "(none)"' <<<"$page"
  next=$(jq -r '.nextMarker // {} | select(.nextpartitionkey) | "nextpartitionkey=\(.nextpartitionkey) nextrowkey=\(.nextrowkey)"' <<<"$page")
  [ -n "$next" ] || break
  read -ra marker <<<"--marker $next"
done) || { echo "The query failed; no counts printed." >&2; exit 1; }
[ -n "$tags" ] && sort <<<"$tags" | uniq -c | sort -rn
```

## Behind a proxy

The chat API tells visitors apart by their address, for the per-visitor limits. Behind a proxy every connection comes from the proxy, so the API has to read the visitor's address from a header the proxy adds. It only does that for the proxies you list, so a visitor can't pick their own address by sending the header themselves.

| Setting | Default | What it does |
| --- | --- | --- |
| `Chat:Proxy:TrustedProxies` | (none) | Addresses or CIDR ranges of the proxies in front of the API. |
| `Chat:Proxy:ForwardedForHeader` | `X-Forwarded-For` | The header that carries the visitor's address. |
| `Chat:Proxy:ForwardLimit` | 1 | How many proxies sit in front of the API: how many addresses to read from the right of the header. Every one of them must be trusted. |

The MCP server uses the same three settings under `Mcp:Proxy` (`Mcp:Proxy:TrustedProxies`, `Mcp:Proxy:ForwardedForHeader`, `Mcp:Proxy:ForwardLimit`).

Examples:

**Bare, no proxy.** Leave everything unset. The connection's own address is used.

**Behind your own reverse proxy** (nginx, Caddy, a load balancer) at 10.0.0.5:

```
Chat__Proxy__TrustedProxies__0=10.0.0.5
```

**Behind a container platform's ingress** whose address isn't fixed, when the API can only be reached through the ingress (no public port of its own):

```
Chat__Proxy__TrustedProxies__0=0.0.0.0/0
Chat__Proxy__TrustedProxies__1=::/0
```

Trusting every address is only safe when nothing but the ingress can reach the API. With `ForwardLimit` 1, only the last address in the header is read, which is the one the ingress added.

**Behind an edge service and a platform ingress** (two hops: the edge adds the visitor's address, then the ingress adds the edge server's):

```
Chat__Proxy__TrustedProxies__0=0.0.0.0/0
Chat__Proxy__TrustedProxies__1=::/0
Chat__Proxy__ForwardLimit=2
```

Lock the API down so it only accepts traffic from the edge service (most platforms can filter by the edge's published ranges or by a header the edge adds), or a visitor could skip the edge and write the second address themselves.

**Behind an edge service that sends its own single-address header**, such as `CF-Connecting-IP` or `True-Client-IP`:

```
Chat__Proxy__TrustedProxies__0=<the edge's published ranges, or 0.0.0.0/0 if only the edge can reach the API>
Chat__Proxy__ForwardedForHeader=True-Client-IP
```

### Before you trust a proxy

The API believes whatever address the trusted proxies hand it, so check these against your real setup before going public:

- **Trust as little as you can.** List the proxy's own addresses or the edge's published ranges when you know them; use `0.0.0.0/0` and `::/0` only when nothing else can reach the API.
- **No way around the proxy.** The API's own address and port must not be reachable from the internet directly (no public IP, a firewall or platform rule, or an access restriction to the edge's ranges or a secret header it adds). Otherwise anyone can send the header themselves.
- **The proxy writes the header, not the visitor.** Each trusted hop must add the address it saw (`X-Forwarded-For`) or overwrite the single-address header with it, never pass a visitor's copy through untouched. Check your edge's documentation for this, especially for a custom single-address header.
- **The hop count is fixed.** `ForwardLimit` must equal the number of proxies on every path to the API. A path with fewer hops would let a visitor's own header entry be read as their address.

You can check the result by sending a request with a made-up `X-Forwarded-For` through the public address and confirming it doesn't change which limit you hit.

## Request rate limits

Before a request reaches the usage guard or the model, the chat endpoints and `POST /match` apply ASP.NET Core's rate limiter, with one count for all of them. It stops bursts cheaply; the hourly limits and the daily token budget still apply after it. With [related work](job-match.md#related-work) on, a job posting can take up to 20 seconds, and counts towards `MaxConcurrent` all that time. A proxy in front of the API has to allow for that wait.

| Setting | Default | What it does |
| --- | --- | --- |
| `Chat:RateLimits:PerClientPerMinute` | 10 | Requests per visitor per minute. |
| `Chat:RateLimits:AllClientsPerMinute` | 300 | Requests from everyone together per minute. |
| `Chat:RateLimits:MaxConcurrent` | 32 | Requests handled at the same time. |

0 turns a limit off. A request over a limit gets `429` with a `Retry-After` header (seconds until the minute window reopens, or 1 for the concurrency limit) and the usual JSON body (`outcome: LimitReached`), so the reference front end shows it like any other limit. The concurrency limit is checked first, so a request turned away because the server is busy doesn't use up the visitor's per-minute allowance. These limits are counted in each process's memory, not across the deployment: with several instances, each instance allows this much, so divide the numbers by the instance count if you scale out.

The MCP server applies the same three limiters to `/mcp` under `Mcp:RateLimits` (defaults: `120` per client per minute, `600` from all clients per minute, `32` concurrent), returning `429`, `Retry-After` and a JSON-RPC error body. Probes (`/health`, `/alive`) are never limited.

## Human check

Every model call costs the site owner money, so the chat API can ask for a human check before it answers. The default is self-hosted proof of work in the ALTCHA format: no third-party script, no cookie, no personal data.

1. `GET /chat/challenge` returns a puzzle: `algorithm` (`SHA-256`), `challenge`, `salt`, `signature` and `maxnumber`. The salt is always 24 hex digits, `?expires=` with a Unix time, and a closing `&`; the closing `&` keeps the salt and the number apart in the hash, so digits can't be moved from one to the other.
2. The browser finds `n` (0 to `maxnumber`) where SHA-256(`salt` + `n`) in hex equals `challenge`, and sends `{ "solution": "<Base64 JSON>" }` to `POST /chat/session`. The solution is Base64 of `{ algorithm, challenge, number, salt, signature }`, as ALTCHA solvers produce it.
3. The API checks the salt's shape, the number's range, the signature, the hash and the expiry, marks the puzzle as used (each one works once; the record is kept in the chosen store until 10 minutes after the puzzle expires), checks the expiry again, and returns a signed session token with its expiry. A malformed solution gets `400`.
4. `POST /chat` and `POST /match` need that token in the `X-OnRecord-Session` header. Without a valid one it answers `401` with `WWW-Authenticate: OnRecord-HumanCheck`.

The reference front end does all of this by itself (see [chat-front-end.md](chat-front-end.md#human-check)).

| Setting | Default | What it does |
| --- | --- | --- |
| `Chat:HumanCheck:Provider` | `altcha` | `altcha`, or `none` to turn the check off (the Development settings turn it off so Swagger works without a token). |
| `Chat:HumanCheck:Secret` | `Chat:ClientKeySecret`, else random per start | At least 32 characters. Signs puzzles and tokens; set the same one on every instance. Without one, tokens stop working when the server restarts and visitors quietly solve a new puzzle. |
| `Chat:HumanCheck:MaxNumber` | 100,000 | Puzzle size: a browser tries about half this many hashes. Raise it to slow scripts down. |
| `Chat:HumanCheck:ChallengeMinutes` | 10 | How long a puzzle can be solved and used. |
| `Chat:HumanCheck:SessionMinutes` | 120 | How long a session token lasts. |

Proof of work raises the cost of abuse; it doesn't stop a determined attacker with computing power. The rate limits, the hourly question limit and the daily token budget still apply after it. A hosted check could be added as another `IHumanCheck` adapter.

## Model authentication

The chat API signs in to the Claude API in one of two ways, set with `Chat:Model:Auth` (the `anthropic` and `anthropic-meai` providers only):

- **`apikey`** (default): an API key from `Chat:Model:ApiKey` or `ANTHROPIC_API_KEY`. Use this for local runs, with a separate low-limit key kept in User Secrets.
- **`workload-identity`**: no stored key. The host presents a token from its own identity provider, the Claude API exchanges it for an access token that lasts minutes to hours, and the SDK gets a new one before it expires. See Anthropic's [Workload Identity Federation](https://platform.claude.com/docs/en/manage-claude/workload-identity-federation) guide.

| Setting | What it does |
| --- | --- |
| `Chat:Model:WorkloadIdentity:FederationRuleId` | The federation rule id (`fdrl_...`) from the Claude Console. Required. |
| `Chat:Model:WorkloadIdentity:OrganizationId` | The Claude organization id. Required. |
| `Chat:Model:WorkloadIdentity:ServiceAccountId` | The service account (`svac_...`) the rule targets, if it needs one. |
| `Chat:Model:WorkloadIdentity:WorkspaceId` | The workspace (`wrkspc_...` or `default`), when the rule covers more than one. |
| `Chat:Model:WorkloadIdentity:TokenSource` | `azure-managed-identity` or `file`. |
| `Chat:Model:WorkloadIdentity:Audience` | For `azure-managed-identity`: the token audience, `api://<app id>`. |
| `Chat:Model:WorkloadIdentity:ManagedIdentityClientId` | For `azure-managed-identity`: the client id of a user-assigned identity. Leave empty for a system-assigned one. |
| `Chat:Model:WorkloadIdentity:Path` | For `file`: a file holding the token, read again on every exchange (for example a Kubernetes projected service account token). |

The ids are identifiers, not secrets, so they can sit in plain app settings. With `workload-identity` the API **refuses to start** if `Chat:Model:ApiKey`, `ANTHROPIC_API_KEY` or `ANTHROPIC_AUTH_TOKEN` is also set, so a key left behind can't quietly take over. The startup log says which mode is in use (never the token).

### Azure managed identity

Contoso hosts Jordan's chat API on Azure Container Apps with a user-assigned managed identity. Once:

1. **Entra audience.** Create an app registration to act as the audience: set its identifier URI to `api://<app id>`, set `api.requestedAccessTokenVersion` to `2` in its manifest, and create its service principal. It needs no secrets or permissions.
2. **Claude Console** (organization admin). Under Workload identity, connect a Microsoft Entra issuer `https://login.microsoftonline.com/<tenant id>/v2.0` and choose **v2.0** tokens. Then edit the issuer and set **Maximum token lifetime** to **25 hours**. This allows for managed identity tokens whose lifetime (`exp` minus `iat`) slightly exceeds 24 hours. A lower limit can cause `jwt_lifetime_too_long` in the Console's authentication events. Leave single-use tokens enabled.
3. **Federation rule.** One rule per identity: audience `<app id>`, and claims `oid` = the managed identity's principal (object) id and `tid` = the tenant id, with no wildcards. Point it at a service account in the workspace the site should bill to.
4. **App settings.** On the container, without `ANTHROPIC_API_KEY`:

   ```text
   Chat__Model__Auth=workload-identity
   Chat__Model__WorkloadIdentity__FederationRuleId=fdrl_...
   Chat__Model__WorkloadIdentity__OrganizationId=<organization id>
   Chat__Model__WorkloadIdentity__ServiceAccountId=svac_...
   Chat__Model__WorkloadIdentity__TokenSource=azure-managed-identity
   Chat__Model__WorkloadIdentity__Audience=api://<app id>
   Chat__Model__WorkloadIdentity__ManagedIdentityClientId=<the identity's client id>
   ```

Remove the key in two rollouts. First deploy the new settings with `ANTHROPIC_API_KEY` gone from the container but the platform's secret still defined, so the previous revision can still be reactivated. Ask a question the FAQ doesn't cover (greetings and FAQ answers never reach the model) and check the Claude Console's usage shows it under the new service account. Then remove the secret in a second rollout, and only after that delete and revoke the key.

To roll back before the key is revoked, set `Chat__Model__Auth=apikey` and put the key back. Disabling the rule in the Console cuts the app off at once.

### Trying it locally

`apikey` stays the default, so `dotnet run`, User Secrets, `compose.yaml` and the AppHost need no change. To try the federation path without Azure, add a second rule that matches your own Entra sign-in (`oid` of your user), save a token to a file and use the `file` source:

```bash
unset ANTHROPIC_API_KEY ANTHROPIC_AUTH_TOKEN
token_file="$(mktemp)"            # readable by you only
trap 'rm -f "$token_file"' EXIT
az account get-access-token --resource api://<app id> --query accessToken -o tsv > "$token_file"
Chat__Model__Auth=workload-identity \
Chat__Model__WorkloadIdentity__FederationRuleId=fdrl_... \
Chat__Model__WorkloadIdentity__OrganizationId=<organization id> \
Chat__Model__WorkloadIdentity__ServiceAccountId=svac_... \
Chat__Model__WorkloadIdentity__TokenSource=file \
Chat__Model__WorkloadIdentity__Path="$token_file" \
  dotnet run --project src/OnRecord.ChatApi
```

The file isn't refreshed, so this lasts as long as the token (about an hour). If `Chat:Model:ApiKey` is in your User Secrets, the API refuses to start: clear it for this run, for example with `Chat__Model__ApiKey=` on the same command.

## CORS

`Chat:AllowedOrigins` lists the sites allowed to call the chat API from a browser. The API allows `GET` and `POST`, the `Content-Type` and `X-OnRecord-Session` (session token) request headers, and lets the page read `Retry-After`.

For browser-based MCP clients connecting directly to `/mcp`, set `Mcp:AllowedOrigins` to the allowed origins (or `*` on a public read-only server). The MCP server validates the `Origin` header on `/mcp` per the Streamable HTTP specification: requests without an `Origin` header (non-browser MCP clients) are allowed, while requests carrying an unlisted, malformed or opaque (`null`) `Origin` receive `403 Forbidden`. For allowed origins, CORS allows `GET`, `POST` and `DELETE`, the Streamable HTTP headers `Content-Type`, `Accept`, `MCP-Protocol-Version`, `Mcp-Session-Id`, `Last-Event-ID`, `Mcp-Method` and `Mcp-Name`, and exposes `Retry-After`, `Mcp-Session-Id` and `MCP-Protocol-Version`.

## Several instances

- **Limits:** use `azure-tables` (or your own shared store) and set the same `Chat:ClientKeySecret` on every instance.
- **Log:** two instances never overwrite each other's turns. One question at a time per conversation is only enforced inside one process, though, so two follow-ups sent at once to different instances may each be answered without the other's turn as context. For a personal site, one instance is enough and avoids this.
