#!/usr/bin/env bash
# Prints the id of the draft release that Release Drafter maintains (the one draft that isn't a prerelease), or nothing
# when there is none yet. Stops when there is more than one, rather than guess which draft to change.
#   scripts/release/find-draft.sh <owner/repo>
set -euo pipefail

repo="$1"
ids="$(gh api "repos/$repo/releases?per_page=100" --jq '.[] | select(.draft and (.prerelease | not)) | .id')"
count="$(printf '%s' "$ids" | grep -c . || true)"
if [ "$count" -gt 1 ]; then
  echo "error: $count draft releases ($(echo "$ids" | paste -sd, -)). Delete the extra drafts so only one is left." >&2
  exit 1
fi
printf '%s\n' "$ids"
