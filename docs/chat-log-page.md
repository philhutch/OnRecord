# Chat log page design

Status: **approved, and being built.** Tracking issue: [#187](https://github.com/philhutch/OnRecord/issues/187).

A small private web page where the owner of a site reads what visitors asked the chat. The chat API already keeps that log ([hosting.md](hosting.md#where-limits-and-the-log-are-kept)), but today the only way to read it is to look at raw rows in the store. The examples use the made-up person in `examples/jordan-sample/`.

![Wide: the list of chats on the left, the open chat on the right](design/chat-log/wide.png)

![Phone: the list, a chat, and the same chat in the dark theme](design/chat-log/phone.png)

Every chat in the pictures is made up. Source: [`chat-log.html`](design/chat-log/chat-log.html), which uses the real stylesheet. The sign-in page belongs to the sign-in provider, so it isn't shown.

## What it does

- Lists the chats that are still kept, newest first, in the time zone of the reader's device. Each shows its first question (or the first line of a job posting), when it was, how many questions, and its [link source tag](hosting.md#where-chats-come-from-link-source-tags).
- Opens a chat to show every question and answer, and the lookups behind each answer. An answer that was translated for the visitor also shows the draft in the record's language.
- Searches questions and answers, and filters by source tag, job postings and **Unanswered**: the chats where a question got the "not on record" reply, or no full answer. Those show Jordan what to add to the knowledge folder.

It only reads. It can't change, delete or export anything. Calls to the MCP server aren't logged, so they aren't shown.

## Where it fits

A new host in the solution, `OnRecord.ChatLog`, beside the chat API and the MCP server. Like them, it only wires things together.

```text
visitor ──> chat API ───── writes ─────> log store (SQLite or Azure Table Storage)
                                              │
owner ───> chat log page ── reads only ───────┘
               │
               └── sign-in provider: is this one of the listed accounts?
```

It is a separate app, not part of the chat API, so the public API holds no sign-in and no way to list chats. The page can also run with read-only access to the log.

### Sharing the chat API's log code

| Piece | Layer | Change |
| --- | --- | --- |
| `IConversationReader` | Application | New port: list the conversations that started since a given time. `IConversationLog` can only fetch one conversation by its id. |
| `TableConversationReader`, `SqliteConversationReader` | Infrastructure | New, in the same projects as the two log classes. Each shares one function with its log class that turns stored rows into a `Conversation`, so the column names are written once. |
| `ConversationTurn.ReplyKind` | Application | New and optional: whether the answer came from the record, an approved answer, a declined topic or small talk, or wasn't on record. The chat already works this out and then drops it. |
| `OnRecord.ChatLog` | Host | The sign-in, the page and `GET /api/chats`. |

- **One test for both sides.** Every store runs the same test: write chats with the chat API's log, read them with the page's reader, and compare. A change to the log format that the page can't read then fails OnRecord's own build. Azure Table Storage is tested against Azurite, as it is today.
- **Same release.** The page and the chat API come from one OnRecord release, so a site that pins a version always gets a matching pair.
- **Reading needs no write access.** Today `TableConversationLog` creates its tables before every first use, even to read, which a read-only identity isn't allowed to do. The reader never creates or changes anything. A table or file that doesn't exist yet is an empty list. A store that refuses access is an error that the page shows, so a missing permission never looks like an empty log.
- **`ReplyKind` makes Unanswered reliable.** Comparing each answer with the policy's `unknownAnswer` would miss translated replies, replies with a masked email address, and older wording. A stored kind needs no text comparison, and the page needs no knowledge folder. Chats logged before the upgrade have no kind, so that filter can't find them. They still show in the list until they expire.
- The in-memory store can't be read from another process, so the page doesn't support it.

## Sign-in

Any OpenID Connect provider, through ASP.NET Core's own handler, so there is no library for one provider.

| Setting | What it is |
| --- | --- |
| `ChatLog:SignIn:Authority` | The provider, such as `https://login.microsoftonline.com/<tenant id>/v2.0` or `https://accounts.google.com`. A Microsoft Entra address must name one tenant. |
| `ChatLog:SignIn:ClientId` | The id the provider gave the app. |
| `ChatLog:SignIn:ClientSecret` | The app's secret, for a provider that needs one. Keep it in a secret store. |
| `ChatLog:SignIn:TokenSource` | In place of a secret: `azure-managed-identity`, or `file` for a token that the platform writes to disk. The same two choices as the chat API's [model sign-in](hosting.md#model-authentication), with `ManagedIdentityClientId` and `Path` beside them. |
| `ChatLog:SignIn:AllowedUsers` | The accounts that may read the log, by the provider's permanent id for each. |
| `ChatLog:SignIn:UserClaim` | The claim that holds that id: `sub` (the default) or `oid`, the object id in Microsoft Entra. |

At the provider, allow the redirect addresses `https://<the page's address>/signin-oidc` and, for signing out, `https://<the page's address>/signout-callback-oidc`.

- **Everyone else is refused by default.** Every address needs a listed account unless the code exempts it. Only the health checks are exempt, and they say nothing about the log.
- **No setting, no page.** The app won't start without a provider, a client id and at least one allowed account.
- **Email addresses can't be used in the list.** They can change hands, and not every provider checks them.
- The page redirects to the provider. Every other address answers 401 instead, such as `GET /api/chats`, and the page then reloads itself, so an expired sign-in recovers cleanly.
- Someone who signs in with an account that isn't listed gets a page that says so, with a link to use another account.
- A sign-in lasts eight hours, or until the app restarts.

Two examples:

- **Jordan on Microsoft Entra, with no stored secret:** a single-tenant app registration that trusts the container's user-assigned managed identity, `TokenSource` set to `azure-managed-identity`, `UserClaim` set to `oid`, and Jordan's object id in the list.
- **Jordan on Google:** a client id and secret from Google, and Jordan's `sub` in the list.

## Running it locally

`OnRecord.ChatLog` is a project in `OnRecord.slnx`, and `OnRecord.AppHost` starts it with the chat API, the MCP server and the site preview. Press F5 or run `dotnet run --project src/OnRecord.AppHost`, and the Aspire dashboard shows **Chat log** with a link, its health and its traces. It still needs no Docker and no cloud account.

- **The log** is the local one. The page's Development settings point it at the SQLite file that the local chat API already writes (`data/onrecord.db` in that project's folder). Ask something in **Site preview**, reload **Chat log**, and the chat is there. Before the first question the list is empty and says so.
- **The sign-in** is a local one. `ChatLog:SignIn:Provider` is `oidc` everywhere except in the Development settings, which set it to `local`. That signs in a made-up "Local user" with no password and then goes through the same rules as a real one. The app refuses to start with it unless all of these hold:
  - the environment is Development, which the released image never is by default;
  - the app listens only on this computer, and answers only to `localhost`;
  - the log is a SQLite file or the local storage emulator (Azurite). Real visitors' chats in the cloud always need a real sign-in.
- **To try a real provider locally,** put the `ChatLog:SignIn` settings in the project's User Secrets, which win over the Development settings. Include `Provider` set to `oidc`, and add `http://localhost:5082/signin-oidc` to the provider's allowed redirects.

It also runs on its own with `dotnet run --project src/OnRecord.ChatLog`, on http://localhost:5082 and with the same settings.

## How it stays private

| Risk | What stops it |
| --- | --- |
| Someone else signs in | Only listed accounts get in. Everyone else sees none of the log. |
| A new address is added without a check | The rule covers every address by default. A test asks for each one without a sign-in and as an account that isn't listed. |
| The local sign-in reaches a real site | The app won't start with it outside Development, on a public address, or with a cloud log. |
| The page is used to change the log | It has no code that writes, and can run with a read-only identity. |
| A visitor types code into the chat to attack the page | Everything from the log is shown as plain text, never as HTML, and a strict Content Security Policy blocks any script that isn't the page's own. |
| Chats leak into other logs or caches | Search runs in the page, so neither chats nor searches are in any address, trace or server log. Responses are marked not to be stored or indexed. |

What is left: whoever gets into a listed account can read the log, and a serious bug in the app could show it. So the app stays small, and the account needs two-step verification or a passkey.

## Hosting it

- **Image:** each release publishes `onrecord-chat-log` beside the other two, listed in the [release manifest](releases.md#the-manifest). It needs no knowledge folder and no volume of its own, so a site can run it as released, by digest.
- **Settings:** the same `Chat:Store` settings as the chat API, so both are pointed at the log in the same way, plus `Chat:Log:RetentionDays` and the sign-in above.
- **Azure Table Storage:** give the app its own identity with `Storage Table Data Reader` on the conversations table alone.
- **SQLite:** the page must run on the same machine and see the same file. The chat API's volume is mounted in both containers.
- **Behind a proxy** that ends HTTPS, the app reads the original scheme from the proxy's header, as the redirect back from the provider needs `https`.
- **One instance** is enough, and it can scale to zero. It then takes a few seconds to wake, and may ask for a new sign-in.
- **Check each deploy** without a sign-in: `/` must redirect to the provider and `/api/chats` must answer 401.

The first version sends the whole log to the page at once. That suits thousands of chats. A busier site would need paging.

## Choices and reasons

| Choice | Why | Considered instead |
| --- | --- | --- |
| In OnRecord | It shares the log code, every site can use it, and it is built and tested once. | An app in each site's repository. Each would need its own copy of the column names, with nothing to notice when they change. |
| A separate app | The public API keeps no sign-in and no list of chats, and the page can have read-only access. | A page inside the chat API. One less app, but a bug in the public service could open the whole log. |
| The sign-in is in the app | It is tested with the code and no hosting setting can turn it off. | A sign-in in front of the app, such as a platform's built-in one or a proxy. If that is switched off or bypassed, the page is open. |
| Standard OpenID Connect | One set of settings for every provider. | A library for one provider. Less to write for that one, but no use to anyone else. |
| A local sign-in with strict limits | F5 works with nothing to set up, as for the other apps. | A sign-in server in a container, which needs Docker; or a real provider, which needs an account before the first run. |
| A server that reads the log | The browser never holds a storage key. | A static page that reads the store from the browser. Nothing to run, but a bug in the page could leak access to the storage. |

## Steps

1. **The reader:** the port, both stores, `ReplyKind` and the shared test.
2. **The app:** sign-in, page, local sign-in and the AppHost entry. Checked on a phone and a wide window, in both themes, with made-up chats.
3. **The image:** Dockerfile, a container check in CI, the release workflow, and the docs that list the hosts and images (README, its layers diagram, hosting, containers and releases).

To prove on the way:

- The managed-identity sign-in, which needs a real tenant. If it doesn't work there, a client secret does the same job.
- That SQLite can be read while the chat API is running and after it has stopped.

## Sources

Checked on 1 January 2027: [an Entra app that trusts a managed identity](https://learn.microsoft.com/en-us/entra/workload-id/workload-identity-federation-config-app-trust-managed-identity) (user-assigned only, same tenant), [sending a client assertion from ASP.NET Core](https://damienbod.com/2025/02/24/use-client-assertions-in-openid-connect-and-asp-net-core/), [Google's advice to use `sub`, never the email address](https://developers.google.com/identity/openid-connect/openid-connect).
