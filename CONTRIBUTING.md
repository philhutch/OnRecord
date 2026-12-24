# Contributing to OnRecord

Thanks for taking an interest. Issues and pull requests are welcome, from small fixes to new adapters.

## The one rule that matters most

OnRecord is a generic engine, and it must never contain a real person's data. Examples, tests, docs, issues, pull requests and commit messages use only the made-up person in [`examples/jordan-sample`](examples/jordan-sample) and the fictional companies Contoso, Fabrikam and Northwind. Don't paste text from your own resume or knowledge folder into an issue or test, even to show a bug: reproduce it with Jordan instead. Keep your real knowledge folder in a separate, private repository.

The rest of the repository's rules are in [AGENTS.md](AGENTS.md). They are written for AI coding assistants as well as people, and apply to both.

## Before you start

- For anything bigger than a small fix, open an issue first so we can agree on the approach. Check the [open issues](https://github.com/philhutch/OnRecord/issues) and pull requests so work isn't duplicated.
- Security problems go through private reporting, not issues: see [SECURITY.md](SECURITY.md).

## Setting up

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Docker is optional; it runs the Azure Table Storage tests (through Azurite) and the container images.

```
git clone https://github.com/philhutch/OnRecord.git
cd OnRecord
git config core.hooksPath .githooks     # privacy check before each commit
dotnet test OnRecord.slnx
```

See the [README](README.md) for running the MCP server, the chat API and the site preview.

## Making a change

- **Keep the layers clean.** `OnRecord.Domain` depends on nothing. `OnRecord.Application` depends only on Domain and defines the ports. `OnRecord.Infrastructure` implements them. Hosts only wire things together.
- **No language model in the lookups.** `RecordQueries` stays deterministic; the chat API and MCP server call it as tools.
- **Tests:** xUnit, one test project per layer. Add or update tests with each change, and run `dotnet test OnRecord.slnx`. Changes to the chat front end (`chat.js`, `onrecord.css`, the landing template) also run the browser tests in `tests/web`: `npm ci`, `npx playwright install chromium` once, then `npm test`. They load the default template in Chromium against a fake chat API.
- **Front-end changes** follow the [design and style guide](docs/design.md). A change to the style updates the guide too.
- **Knowledge format changes** also update [`docs/knowledge-format.md`](docs/knowledge-format.md) and the Jordan example.
- **Privacy check:** `scripts/privacy-check.sh --all` must pass. It blocks keys and any term in your own git-ignored `.privacy/denylist.txt`, so you can list your own private names there.

## Pull requests

- One topic per pull request, on its own branch. The pull request template asks for the linked issue, a summary and what you verified.
- CI builds, runs the tests and the privacy check, and smoke-tests the container images. Both checks must pass before merging.
- **Label it** `breaking`, `enhancement`, `bug`, `documentation` or `dependencies`. The label picks its section in the release notes and the next version. A `breaking` pull request (one that makes a site change its knowledge folder, templates, settings or API calls) needs a `## Migration` section saying what to change. See [docs/releases.md](docs/releases.md).
- Reviews follow the **Review style** section of [AGENTS.md](AGENTS.md): a one-line verdict, and findings tagged Blocking, Should fix or Nit.

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE), and that you'll follow the [Code of Conduct](CODE_OF_CONDUCT.md).
