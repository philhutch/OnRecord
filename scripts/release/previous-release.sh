#!/usr/bin/env bash
# Prints the tag of the latest published release, or nothing when there is none yet. Exits 1 when the lookup fails,
# so a failure is never read as "first release".
#   scripts/release/previous-release.sh <owner/repo>
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
status=0
tag="$("$here/gh-get.sh" "repos/$1/releases/latest" .tag_name)" || status=$?
case "$status" in
  0) printf '%s\n' "$tag" ;;
  3) ;;
  *) echo "error: couldn't look up the latest release." >&2; exit 1 ;;
esac
