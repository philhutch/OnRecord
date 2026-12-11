# Hosting the chat API

OnRecord runs anywhere .NET runs: a single server, a container platform, or a cloud service. Nothing in it needs a particular cloud. This page covers what to decide when you host the chat API yourself. The examples use the made-up person in `examples/jordan-sample`.

## Where limits and the log are kept

The chat API keeps two kinds of state: the usage limits (each visitor's questions in the last hour, and the site-wide daily token budget) and the conversation log. Pick a store with `Chat:Store:Provider`.

| Store | Setting | Survives a restart | Several instances | Needs |
| --- | --- | --- | --- | --- |
| SQLite (default) | `sqlite` | Yes, if the file is on a persistent disk | Only processes on the same machine | Nothing |
| Memory | `memory` | No | No | Nothing |
| Azure Table Storage | `azure-tables` | Yes | Yes | A storage account (or Azurite locally) |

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

Conversations are kept for `Chat:Log:RetentionDays` (90), counted from the first question. Neither SQLite nor Table Storage deletes rows by itself, so:

- an expired conversation is hidden as soon as it expires, and
- the server deletes expired conversations, and limit rows for visitors who haven't asked in the last hour, when it starts and every `Chat:Store:CleanupIntervalHours` (6).

A host that scales to zero may never stay up long enough for the timer. Run the same cleanup as a scheduled job instead (a cron job, a Kubernetes CronJob or a container platform's scheduled job), with the same settings as the API:

```
dotnet OnRecord.ChatApi.dll --cleanup
```

It deletes what has expired and exits.

### What the stores hold about visitors

The conversation log holds the question and answer text (emails and phone numbers masked), the tools called and the times, under a random conversation id. It holds no address and no client key.

The limit store holds, for up to an hour after a visitor's last question, an opaque key for that visitor and the times of their questions. The key is an HMAC of their address. Set `Chat:ClientKeySecret` (at least 32 random characters, kept in a secret store) so the key stays the same across restarts and instances; otherwise a new secret is made each time the server starts, and per-visitor limits start over with it. The daily budget is not affected either way.

## Several instances

- **Limits:** use `azure-tables` (or your own shared store) and set the same `Chat:ClientKeySecret` on every instance.
- **Log:** two instances never overwrite each other's turns. One question at a time per conversation is only enforced inside one process, though, so two follow-ups sent at once to different instances may each be answered without the other's turn as context. For a personal site, one instance is enough and avoids this.
