#!/usr/bin/env bash
# For the Release drafter workflow: whether the draft is prepared (has a manifest, so it is left alone), and the version
# to start from when nothing is published yet. Prints GITHUB_OUTPUT lines:
#   prepared=true|false
#   version=0.1.0 (no release yet) or version= (let the labels decide)
#   scripts/release/draft-state.sh <owner/repo>
# Any failed lookup exits non-zero, so the workflow stops rather than rewrite a prepared draft.
set -euo pipefail

repo="$1"
here="$(cd "$(dirname "$0")" && pwd)"

draft="$("$here/find-draft.sh" "$repo")"
prepared=false
if [ -n "$draft" ]; then
  prepared="$(gh api "repos/$repo/releases/$draft" --jq 'any(.assets[]; .name == "release-manifest.json")')"
fi
case "$prepared" in
  true | false) ;;
  *) echo "error: unexpected answer about draft $draft: $prepared" >&2; exit 1 ;;
esac

previous="$("$here/previous-release.sh" "$repo")"
version=""
[ -n "$previous" ] || version=0.1.0

echo "prepared=$prepared"
echo "version=$version"
