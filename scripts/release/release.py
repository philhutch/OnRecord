#!/usr/bin/env python3
"""Release helpers for OnRecord's GitHub workflows. Standard library only. See docs/releases.md.

  release.py migration-note --body-file <file>
      Print the "## Migration" section of a pull request body. Exit 1 if it is missing or still the placeholder.

  release.py manifest --version <x.y.z> --commit <sha> --repository <owner/name> --prs <file> --assets <folder>
                      [--previous <x.y.z>] [--image <name>=<reference>@<digest> ...] --out <file>
      Write release-manifest.json. --prs is a JSON list of {number, title, labels, body} for the pull requests in
      the release. Every file in --assets is listed with its SHA-256.

  release.py verify --manifest <file> --assets <folder>
      Check that every asset named in the manifest is in the folder with the same size and SHA-256.
"""

import argparse
import hashlib
import json
import os
import re
import sys

SCHEMA_VERSION = 1
BREAKING_LABEL = "breaking"
MANIFEST_NAME = "release-manifest.json"
HEADING = re.compile(r"^#{1,6}\s+(.*?)\s*#*\s*$")
FENCE = re.compile(r"^\s{0,3}(`{3,}|~{3,})")
VERSION = re.compile(r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$")
IMAGE = re.compile(r"^(?P<name>[a-z0-9-]+)=(?P<ref>[^@\s]+)@(?P<digest>sha256:[0-9a-f]{64})$")


def _without_comments(line, in_comment):
    """The part of a line outside HTML comments, and whether a comment is still open at its end."""
    visible = []
    while line:
        if in_comment:
            close = line.find("-->")
            if close < 0:
                return "".join(visible), True
            line, in_comment = line[close + 3:], False
        else:
            start = line.find("<!--")
            if start < 0:
                visible.append(line)
                break
            visible.append(line[:start])
            line, in_comment = line[start + 4:], True
    return "".join(visible), in_comment


def migration_note(body):
    """The text under a "Migration" heading, or "" when there is none.

    HTML comments are dropped, so a heading or text hidden in one doesn't count. Inside a fenced code block nothing is
    a heading or a comment: "#" lines and "<!--" stay as they are.
    """
    lines = (body or "").replace("\r\n", "\n").split("\n")
    collecting, level, found, fence, in_comment = False, 0, [], None, False
    for line in lines:
        if fence is not None:
            # The block ends at a fence of the same character, at least as long, with nothing after it.
            closer = FENCE.match(line)
            if closer and closer.group(1)[0] == fence[0] and len(closer.group(1)) >= len(fence) \
                    and not line.strip()[len(closer.group(1)):].strip():
                fence = None
            if collecting:
                found.append(line)
            continue
        visible, in_comment = _without_comments(line, in_comment)
        opener = FENCE.match(visible)
        if opener:
            fence = opener.group(1)
        else:
            heading = HEADING.match(visible)
            if heading:
                depth = len(visible) - len(visible.lstrip("#"))
                if collecting and depth <= level:
                    break
                if not collecting and heading.group(1).lower().startswith("migration"):
                    collecting, level = True, depth
                    continue
        if collecting:
            found.append(visible)
    return "\n".join(found).strip()


def parse_version(text):
    match = VERSION.match(text or "")
    if not match:
        raise ValueError(f"'{text}' is not a version like 1.2.3")
    return tuple(int(part) for part in match.groups())


def is_breaking_bump(previous, version):
    """While on 0.x a breaking change bumps the minor version; from 1.0 the major."""
    old, new = parse_version(previous), parse_version(version)
    if new <= old:
        raise ValueError(f"version {version} is not newer than the previous release {previous}")
    return new[0] > old[0] if old[0] >= 1 else (new[0] > 0 or new[1] > old[1])


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def list_assets(folder):
    names = sorted(name for name in os.listdir(folder) if os.path.isfile(os.path.join(folder, name)))
    return [
        {"name": name, "size": os.path.getsize(os.path.join(folder, name)), "sha256": sha256(os.path.join(folder, name))}
        for name in names
        if name != MANIFEST_NAME
    ]


def build_manifest(version, commit, repository, previous, prs, assets, images):
    if previous is not None and parse_version(version) <= parse_version(previous):
        raise ValueError(f"version {version} is not newer than the previous release {previous}")
    parse_version(version)
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        raise ValueError(f"'{commit}' is not a full commit SHA")
    labelled = [pr for pr in prs if BREAKING_LABEL in pr.get("labels", [])]
    if previous is None:
        labelled = []  # the first release has nothing to migrate from
    if labelled and not is_breaking_bump(previous, version):
        raise ValueError(
            f"pull requests labelled '{BREAKING_LABEL}' ({', '.join('#' + str(pr['number']) for pr in labelled)}) "
            f"need a breaking version bump, but {previous} -> {version} isn't one")
    migrations = []
    for pr in sorted(labelled, key=lambda pr: pr["number"]):
        note = migration_note(pr.get("body"))
        if not note:
            raise ValueError(f"#{pr['number']} is labelled '{BREAKING_LABEL}' but has no Migration section")
        migrations.append({"pullRequest": pr["number"], "title": pr["title"], "notes": note})
    parsed_images = []
    for image in images:
        match = IMAGE.match(image)
        if not match:
            raise ValueError(f"'{image}' is not <name>=<reference>@sha256:<digest>")
        parsed_images.append({
            "name": match["name"],
            "reference": f"{match['ref']}@{match['digest']}",
            "tag": match["ref"],
            "digest": match["digest"],
        })
    return {
        "schemaVersion": SCHEMA_VERSION,
        "version": version,
        "tag": f"v{version}",
        "repository": repository,
        "commit": commit,
        "previousVersion": previous,
        "breaking": bool(migrations),
        "migrations": migrations,
        "pullRequests": sorted(pr["number"] for pr in prs),
        "assets": assets,
        "images": sorted(parsed_images, key=lambda image: image["name"]),
    }


def verify(manifest, folder):
    problems = []
    if manifest.get("schemaVersion") != SCHEMA_VERSION:
        problems.append(f"unknown schemaVersion {manifest.get('schemaVersion')}")
    for asset in manifest.get("assets", []):
        path = os.path.join(folder, asset["name"])
        if not os.path.isfile(path):
            problems.append(f"{asset['name']} is missing")
        elif os.path.getsize(path) != asset["size"] or sha256(path) != asset["sha256"]:
            problems.append(f"{asset['name']} doesn't match its SHA-256 or size")
    if not manifest.get("assets"):
        problems.append("the manifest lists no assets")
    return problems


def main(argv):
    parser = argparse.ArgumentParser(description="OnRecord release helpers. See docs/releases.md.")
    commands = parser.add_subparsers(dest="command", required=True)

    note = commands.add_parser("migration-note")
    note.add_argument("--body-file", required=True)

    make = commands.add_parser("manifest")
    make.add_argument("--version", required=True)
    make.add_argument("--commit", required=True)
    make.add_argument("--repository", required=True)
    make.add_argument("--previous", default="")
    make.add_argument("--prs", required=True)
    make.add_argument("--assets", required=True)
    make.add_argument("--image", action="append", default=[])
    make.add_argument("--out", required=True)

    check = commands.add_parser("verify")
    check.add_argument("--manifest", required=True)
    check.add_argument("--assets", required=True)

    args = parser.parse_args(argv)
    try:
        if args.command == "migration-note":
            with open(args.body_file, encoding="utf-8") as stream:
                text = migration_note(stream.read())
            if not text:
                print("No Migration section, or it still holds only the template comment.", file=sys.stderr)
                return 1
            print(text)
            return 0
        if args.command == "manifest":
            with open(args.prs, encoding="utf-8") as stream:
                prs = json.load(stream)
            manifest = build_manifest(args.version, args.commit, args.repository, args.previous or None, prs,
                                      list_assets(args.assets), args.image)
            with open(args.out, "w", encoding="utf-8") as stream:
                json.dump(manifest, stream, indent=2)
                stream.write("\n")
            print(json.dumps(manifest, indent=2))
            return 0
        with open(args.manifest, encoding="utf-8") as stream:
            problems = verify(json.load(stream), args.assets)
        for problem in problems:
            print(f"error: {problem}", file=sys.stderr)
        return 1 if problems else 0
    except ValueError as error:
        print(f"error: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
