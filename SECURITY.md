# Security policy

OnRecord runs a public chatbot that spends money on a language model and answers on a real person's behalf, so problems that let someone get around its checks matter even when no data is stolen.

## Reporting a problem

Please report security problems privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**. Don't open a public issue or pull request for them.

Include what you found, the steps or a small example that shows it, and which version (release or commit) you tested. Test against your own copy, running the made-up example person in `examples/jordan-sample`, never against someone else's live site.

OnRecord is maintained by one person in their own time, so replies are best effort. You'll hear back once the report has been read, and again when there's a fix. Please give a reasonable time to fix it before you talk about it publicly.

## What counts

Examples of what to report:

- An answer reaching a visitor without the lookups or approved replies behind it, so the bot can be made to say things that aren't on record.
- A way around the human check, session tokens, rate limits, the daily token budget or the conversation's turn limit.
- Reading another visitor's conversation, or the conversation log, through the chat API or the MCP server.
- A way to make either host read files outside its knowledge folder, or to change the folder.
- Secrets such as model API keys showing up in responses, logs or telemetry.
- Anything in the reference front end that would let a page run someone else's script.

Not in scope:

- A model wording something badly or getting a fact wrong while staying within its lookups. Open a normal issue for that.
- Problems in a particular person's deployment or knowledge folder. Tell that site's owner.
- Volume attacks that just send a lot of traffic.
- Problems in third-party packages that are already public. Do tell us if OnRecord uses them in an unsafe way.

## Supported versions

Fixes go to `main` and ship in the next release. Only the latest release is supported: upgrade to it rather than expecting a fix in an older version. Until the first release (`v0.1.0`) is published, `main` is the only supported version. See [docs/releases.md](docs/releases.md).
