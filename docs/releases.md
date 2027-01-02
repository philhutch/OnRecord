# Releases

OnRecord publishes versioned [GitHub Releases](https://github.com/philhutch/OnRecord/releases). Each release is built once, here, so a site built on OnRecord can pin an exact version and deploy it without compiling the engine. This page covers how versions are chosen, what a release holds, how a site uses one, and how the repository owner cuts one.

The examples use the made-up person in [examples/jordan-sample](../examples/jordan-sample) and a site repository for them that we'll call `jordan-site`.

## Versions

Releases follow [Semantic Versioning](https://semver.org) with a `v` prefix: `v0.1.0`, `v0.1.1`, `v0.2.0`.

| Change | While on 0.x | From 1.0 |
| --- | --- | --- |
| Breaking: a site has to change something | minor (`0.1.4` → `0.2.0`) | major |
| Anything else: features, fixes, docs, dependencies | patch (`0.1.4` → `0.1.5`) | minor or patch |

A change is **breaking** when a site that upgrades has to change something of its own:

- the knowledge format ([knowledge-format.md](knowledge-format.md)), such as a renamed field or a new required file;
- SiteBuilder options or the template files a site overrides with `--templates`;
- host settings (configuration keys, environment variables, the image's paths or ports);
- the shape of `POST /chat` or `POST /match`, the MCP tools, or the eval suite format.

There are no floating tags such as `v0` or `v0.1`. A site pins one exact version, so a deploy never picks up an engine change that nobody reviewed.

## What a release holds

| File | What it is |
| --- | --- |
| `onrecord-site-linux-x64.tar.gz` | The site builder (`onrecord-site`) as one self-contained Linux x64 file. Needs no .NET SDK or runtime. |
| `onrecord-eval-linux-x64.tar.gz` | The eval harness (`onrecord-eval`), the same way. Tier 1 needs nothing else; `--live` needs a model key. |
| `release-manifest.json` | What the release is, in a form a script can check (below). |

And three images on GitHub Container Registry, tagged with the version:

- `ghcr.io/philhutch/onrecord-chat-api:vX.Y.Z`
- `ghcr.io/philhutch/onrecord-mcp-server:vX.Y.Z`
- `ghcr.io/philhutch/onrecord-chat-log:vX.Y.Z`, the optional [chat log page](chat-log-page.md)

The tools are published without trimming (`PublishSingleFile` and `SelfContained` only), because the YAML and JSON readers use reflection.

### The manifest

```json
{
  "schemaVersion": 1,
  "version": "0.2.0",
  "tag": "v0.2.0",
  "repository": "philhutch/OnRecord",
  "commit": "<40-character SHA the release was built from>",
  "previousVersion": "0.1.3",
  "breaking": true,
  "migrations": [
    { "pullRequest": 120, "title": "Rename the skills file's alias field", "notes": "Rename `alias:` to `aliases:` in skills.yaml." }
  ],
  "pullRequests": [117, 118, 120],
  "assets": [
    { "name": "onrecord-site-linux-x64.tar.gz", "size": 37270625, "sha256": "<hex>" }
  ],
  "images": [
    { "name": "chat-api", "reference": "ghcr.io/philhutch/onrecord-chat-api:v0.2.0@sha256:<hex>",
      "tag": "ghcr.io/philhutch/onrecord-chat-api:v0.2.0", "digest": "sha256:<hex>" }
  ]
}
```

- `breaking` is true when any pull request in the release carries the `breaking` label, and then `migrations` holds what each one says a site must change. The first release is never breaking.
- `assets` lists every other file with its size and SHA-256. Check them before running anything.
- `images` gives each image by digest. Deploy by digest, so the image can't change under you.
- `schemaVersion` changes only if a field is removed or changes meaning.

Read the manifest rather than the release notes: the notes are written for people and can be edited.

## Using a release from a site

Jordan's site repository keeps the version it uses in one file, say `infra/onrecord.ref`, holding `v0.2.0`. Its workflows then:

1. **Download the manifest** for that tag: `https://github.com/philhutch/OnRecord/releases/download/v0.2.0/release-manifest.json`.
2. **Download the tools** the same way, check each against the manifest's SHA-256, and unpack them. Then check the folder and build the pages:

   ```
   onrecord-site --knowledge knowledge --templates site/templates --out out --api-base https://api.example.com
   onrecord-eval --knowledge knowledge --suite evals/jordan.yaml
   ```

3. **Build the site's images** on top of the released ones, by digest, copying in only the knowledge folder:

   ```dockerfile
   ARG BASE
   FROM ${BASE}
   COPY knowledge /knowledge
   ```

   `docker build --build-arg BASE=ghcr.io/philhutch/onrecord-chat-api:v0.2.0@sha256:<digest> .` takes seconds, because nothing is compiled.

A pull request that changes the site's knowledge folder can run step 2 as its check.

### Upgrading

To move to a newer version, read the manifest of **every** release after the pinned one, not just the newest. If `v0.2.0` is breaking and `v0.2.1` is not, an upgrade from `v0.1.3` to `v0.2.1` is still breaking, and `v0.2.0`'s migration notes still apply.

A site can automate this with a scheduled workflow in its own repository that reads this repository's public Releases API once a day and opens one pull request that changes the pinned version, with the combined notes and a `breaking` label when any release in between was breaking. The owner reviews and merges it. OnRecord holds no credentials for anyone's repository, so it never notifies sites itself.

Rebuilding a site after a later OnRecord release still uses the same files and image digests until the site's pin changes.

## Cutting a release

For the repository owner.

**Labels.** Each pull request gets one of `breaking`, `enhancement`, `bug`, `documentation` or `dependencies` (Dependabot adds the last itself). The label picks the section in the notes and the version: `breaking` bumps the minor version, everything else the patch. An unlabelled pull request still appears, under "Other changes". A pull request labelled `breaking` must have a `## Migration` section in its description saying what a site must change; the **Release checks** workflow fails without one, and the text goes into the manifest.

**The draft.** The **Release drafter** workflow (`.github/workflows/release-drafter.yml`, configured in `.github/release-drafter.yml`) keeps a draft release up to date as pull requests merge into `main`.

**Prepare, then publish.**

1. Run **Prepare release** from `main` (Actions → Prepare release → Run workflow). Leave the version empty to use the one the labels give, or type one.
2. It builds both tools and tests them on the example person.
3. Before it pushes or changes anything, it runs these checks:
   - the version is newer than the last release and isn't already tagged at another commit;
   - there is at most one draft release (it stops rather than guess which one to change);
   - a `breaking` pull request comes with a breaking version bump;
   - each `breaking` pull request has its Migration section.

   A failed lookup on GitHub stops the run too, rather than being read as "no release yet". If a check fails, nothing is pushed and an existing prepared draft stays as it was.
4. It pushes the images, refreshes the draft notes up to that commit (with `docs/release-notes/vX.Y.Z.md` at the top if that file exists), pins the draft to the commit and attaches the two tools. It only replaces the files it owns, so anything else you attached to the draft stays.
5. It checks that the draft still has the right tag and commit, downloads the tools from it and pulls the images by digest **without signing in**, as a site would. Then it checks them against the manifest and the commit and runs the tools on the example person.
6. Only then does it attach `release-manifest.json`, which marks the draft as prepared. If anything fails or the run is cancelled, the manifest isn't there and the draft counts as unprepared.
7. Read the draft on the Releases page and click **Publish release**. Publishing is always a person's step.

While a prepared draft is waiting, later merges don't change it, so the notes, tag and files keep describing the build that was checked. Run **Prepare release** again to take them in.

**Hand-written notes.** For a release that needs a summary above the generated list, add `docs/release-notes/vX.Y.Z.md` in a pull request before preparing it.

**Protection.** Releases are immutable once published (repository setting), and a tag ruleset stops `v*` tags being moved or deleted. A mistake is fixed with a new patch release, never by changing a published one.

**First release of an image.**

- If a new container package starts private, the first **Prepare release** pushes the images and then stops at the anonymous pull. Set the new packages to Public: on your profile's **Packages** tab, open each one, then **Package settings → Change visibility**, and check that each is linked to this repository. Then run **Prepare release** again. A release is never prepared until a site could pull its images.
- Release Drafter adds its own note to the first draft of all about having no earlier release to compare with. Delete it before publishing; the run's summary reminds you.

**At 1.0.** Change the `breaking` category in `.github/release-drafter.yml` to `semver-increment: major`, and update the table at the top of this page.
