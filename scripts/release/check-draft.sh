#!/usr/bin/env bash
# Stops unless the draft release will publish as this tag at this commit. GitHub drops a draft's tag (it becomes
# "untagged-...") when an edit leaves the tag out, and a published release can't be corrected.
#   scripts/release/check-draft.sh <owner/repo> <release id> <tag> <commit>
set -euo pipefail

repo="$1" id="$2" tag="$3" commit="$4"
actual="$(gh api "repos/$repo/releases/$id" --jq '"\(.draft) \(.tag_name) \(.target_commitish)"')"
if [ "$actual" != "true $tag $commit" ]; then
  echo "::error::Release $id is (draft, tag, commit) '$actual', expected 'true $tag $commit'" >&2
  exit 1
fi
