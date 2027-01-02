# Container images

The chat API, the MCP server and the [chat log page](chat-log-page.md) each have a Dockerfile, so anyone can run OnRecord on their own infrastructure: a single server with Docker, Kubernetes, or any container platform. The images build on the official .NET 10 ASP.NET runtime image and run as its non-root `app` user.

| Image | Dockerfile | Listens on | Needs |
| --- | --- | --- | --- |
| Chat API | `src/OnRecord.ChatApi/Dockerfile` | 8080 | A knowledge folder at `/knowledge`, a model id and key, and a volume at `/data` for the default SQLite store |
| MCP server | `src/OnRecord.McpServer/Dockerfile` | 8080 | A knowledge folder at `/knowledge` |
| Chat log page (optional) | `src/OnRecord.ChatLog/Dockerfile` | 8080 | [A sign-in and the accounts that may read the log](chat-log-page.md#sign-in), and the chat API's own volume at `/data` or its Table Storage settings |

Each [release](releases.md) publishes the images to GitHub Container Registry, built once and tagged with the version (`ghcr.io/philhutch/onrecord-chat-api:vX.Y.Z`, `onrecord-mcp-server` and `onrecord-chat-log`); the release manifest gives their digests. To build them yourself, from the repository root:

```
docker build -f src/OnRecord.ChatApi/Dockerfile -t onrecord-chat-api .
docker build -f src/OnRecord.McpServer/Dockerfile -t onrecord-mcp-server .
docker build -f src/OnRecord.ChatLog/Dockerfile -t onrecord-chat-log .
```

## Running the chat API and MCP server locally with the example person

`compose.yaml` builds both images and mounts `examples/jordan-sample`:

```
CHAT_MODEL=claude-opus-5-5 ANTHROPIC_API_KEY=<your key> docker compose up --build
```

Both ports are published on `127.0.0.1` only, so nothing outside your computer can reach them. To keep visitor limits and session tokens across restarts, also set `CHAT_CLIENT_KEY_SECRET` (and optionally `CHAT_HUMAN_CHECK_SECRET`) to 32 or more random characters in your environment.

- Chat API: http://localhost:5081. Check it with `curl localhost:5081/health`.
- MCP server: http://localhost:5080/mcp. Point an MCP client at it.
- To try the reference front end, build the site with `--api-base http://localhost:5081` and serve it from http://localhost:8080 (see [chat-front-end.md](chat-front-end.md)). The compose file already allows that origin.

The images run in the Production environment, so the human check is on: `POST /chat` and `POST /match` need a session token (see [hosting.md](hosting.md#human-check)). The reference front end gets one by itself; with `curl`, set `Chat__HumanCheck__Provider=none` while you try things out.

## The knowledge folder

The images hold no knowledge folder and nothing about any person. The chat log page doesn't need one. Give the other two theirs in either way:

- **Mount it** at run time (as `compose.yaml` does): `-v /path/to/knowledge:/knowledge:ro`.
- **Copy it in** with your site's own Dockerfile, built by your site's workflow:

  ```dockerfile
  FROM onrecord-chat-api
  COPY knowledge /knowledge
  ```

  With a release, start from the published image by digest instead, as in [releases.md](releases.md#using-a-release-from-a-site).

The server checks the folder at startup and stops if it doesn't load, so a broken folder never serves answers. `Knowledge__Path` points somewhere else if you need it to.

## Settings and secrets

Every setting in the README and [hosting.md](hosting.md) can be set as an environment variable, with `__` for each `:` (for example `Chat__Store__Provider=azure-tables`). Secrets go in at run time from your platform's secret store, never into the image:

| Secret | Setting |
| --- | --- |
| Model API key | `ANTHROPIC_API_KEY` (or `GEMINI_API_KEY`), or `Chat__Model__ApiKey` |
| Model sign-in without a key | `Chat__Model__Auth=workload-identity` and the `Chat__Model__WorkloadIdentity__*` ids (not secrets); see [Model authentication](hosting.md#model-authentication) |
| Visitor key secret | `Chat__ClientKeySecret` |
| Human-check secret | `Chat__HumanCheck__Secret` (falls back to the visitor key secret) |
| Chat log page's sign-in, for a provider that needs a secret | `ChatLog__SignIn__ClientSecret` |
| Table Storage | `Chat__Store__AzureTables__ConnectionString`, or a managed identity with `Chat__Store__AzureTables__ServiceUri` |

The images set `ASPNETCORE_HTTP_PORTS=8080`. The chat API and MCP server also set `Knowledge__Path=/knowledge`, the chat API and chat log page set `Chat__Store__Sqlite__Path=/data/onrecord.db`, and the chat API sets `Chat__Search__ModelPath=/search-model`.

## The search model

The chat API and MCP server images hold a small AI model (22 MB) at `/search-model` that helps find work described in other words. It runs inside the container and needs no key or network access. When enabled, it adds about 70 MB of memory and a few seconds to startup; a quarter of a CPU and 512 MB are enough. In the chat API image, it is on by default (`Chat__Search__ModelPath=/search-model`); set `Chat__Search__ModelPath` to an empty value to turn it off. In the MCP server image, it is off by default (zero startup or memory cost); set `Mcp__Search__ModelPath=/search-model` to turn on the optional `search_record` tool. See [search.md](search.md).

Building the image downloads the model from Hugging Face and checks its checksum.

## Storage

With the default SQLite store, mount a volume at `/data`, or the limits and the conversation log go when the container does. A named volume gets the right owner automatically; a folder on the host has to be writable by user id 1654 (`app`). For several instances, or a platform that scales to zero without a persistent disk, use Azure Table Storage or your own store (see [hosting.md](hosting.md#where-limits-and-the-log-are-kept)).

The MCP server calls no external model and keeps no data, so it needs no volume and no secrets.

The chat log page keeps no data either. With SQLite, mount the chat API's volume in it too, on the same machine and not as read-only: the page never changes the log, but SQLite needs to write its own small helper files beside it.

## Probes, cleanup and telemetry

- **Probes:** `GET /health` (ready: every check passes) and `GET /alive` (live). The images have no `HEALTHCHECK` instruction, because container platforms run their own HTTP probes; point them at these paths.
- **Cleanup:** the chat API cleans up expired data when it starts and every `Chat__Store__CleanupIntervalHours`. Where the container may not stay up that long, run the same image as a scheduled job with `--cleanup` added to the command (`docker run ... onrecord-chat-api --cleanup`); it deletes what has expired and exits.
- **Telemetry:** off unless you set `OTEL_EXPORTER_OTLP_ENDPOINT` (and, if needed, `OTEL_EXPORTER_OTLP_HEADERS` and `OTEL_SERVICE_NAME`). Traces, metrics and logs then go to any OpenTelemetry collector. No question or answer text is sent. For Azure Monitor, set `APPLICATIONINSIGHTS_CONNECTION_STRING` instead. If the Application Insights resource has local authentication turned off, also set `APPLICATIONINSIGHTS_AUTHENTICATION_STRING=Authorization=AAD;ClientId=<client id>` (or just `Authorization=AAD` for a system-assigned identity) and give that managed identity the **Monitoring Metrics Publisher** role on the resource. A value in any other form stops the container at startup.

## One chat API instance

Run one chat API instance unless you have read "Several instances" in [hosting.md](hosting.md#several-instances): the one-question-at-a-time rule for each conversation is kept inside one process. The MCP server is stateless and can run as many instances as you like. Run one instance of the chat log page, because a sign-in is only known to the instance that made it.

## Behind a proxy

Most container platforms put an ingress proxy in front of the container. Set `Chat__Proxy__TrustedProxies__0` for the chat API and `Mcp__Proxy__TrustedProxies__0` for the MCP server (and `ForwardLimit` if needed) as in [hosting.md](hosting.md#behind-a-proxy), or every visitor shares one limit. The chat log page needs no such setting.
