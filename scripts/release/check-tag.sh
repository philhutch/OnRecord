#!/usr/bin/env bash
# Stops a release whose version is already published, or whose tag already exists at another commit.
#   scripts/release/check-tag.sh <owner/repo> <tag> <commit SHA>
# Exits 0 when the tag is free or already points at the commit, and 1 otherwise, including when a lookup fails.
set -uo pipefail

repo="$1" tag="$2" sha="$3"
here="$(cd "$(dirname "$0")" && pwd)"

# Only published releases answer here: a published version is never prepared again.
status=0
"$here/gh-get.sh" "repos/$repo/releases/tags/$tag" .id > /dev/null || status=$?
case "$status" in
  0) echo "error: $tag is already published. Use a newer version." >&2; exit 1 ;;
  3) ;;
  *) echo "error: couldn't check whether $tag is published." >&2; exit 1 ;;
esac

status=0
ref="$("$here/gh-get.sh" "repos/$repo/git/ref/tags/$tag" '.object | "\(.type) \(.sha)"')" || status=$?
case "$status" in
  0) ;;
  3) exit 0 ;; # no tag yet: publishing creates it at the pinned commit
  *) echo "error: couldn't look up the tag $tag." >&2; exit 1 ;;
esac

read -r type object <<< "$ref"
case "$type" in
  commit) commit="$object" ;;
  tag)
    # An annotated tag points at a tag object, which points at the commit.
    commit="$("$here/gh-get.sh" "repos/$repo/git/tags/$object" .object.sha)" \
      || { echo "error: couldn't read the annotated tag $tag." >&2; exit 1; } ;;
  *) echo "error: $tag points at a $type, not a commit." >&2; exit 1 ;;
esac

if [ "$commit" != "$sha" ]; then
  echo "error: $tag already exists at $commit, not $sha." >&2
  exit 1
fi
