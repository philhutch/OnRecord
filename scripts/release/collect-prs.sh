#!/usr/bin/env bash
# Lists the merged pull requests in a release as JSON, for release.py manifest. Needs gh and jq.
#   scripts/release/collect-prs.sh <owner/repo> <previous tag, or "" for the first release> <commit SHA> > prs.json
set -euo pipefail

repo="$1" previous="$2" sha="$3"
commits="$(mktemp)"
trap 'rm -f "$commits"' EXIT

# The compare API returns at most 250 commits in one response, but pages past that with per_page and page, so a long
# gap between releases is still listed in full.
page=1
while :; do
  if [ -n "$previous" ]; then
    batch="$(gh api "repos/$repo/compare/$previous...$sha?per_page=100&page=$page" --jq '.commits[].sha')"
  else
    batch="$(gh api "repos/$repo/commits?sha=$sha&per_page=100&page=$page" --jq '.[].sha')"
  fi
  [ -z "$batch" ] && break
  printf '%s\n' "$batch" >> "$commits"
  [ "$(printf '%s\n' "$batch" | wc -l)" -lt 100 ] && break
  page=$((page + 1))
done

while read -r commit; do
  [ -n "$commit" ] || continue
  gh api "repos/$repo/commits/$commit/pulls" \
    --jq '.[] | select(.merged_at != null) | {number, title, labels: [.labels[].name], body: (.body // "")}'
done < "$commits" | jq -s 'unique_by(.number)'
