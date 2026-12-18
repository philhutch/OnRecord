#!/usr/bin/env bash
# GETs a GitHub API path and tells "not found" apart from a failed lookup, so a network or permission error never
# reads as "there is no release" or "there is no tag".
#   scripts/release/gh-get.sh <api path> [jq filter]
# Prints the result and exits 0 when found, prints nothing and exits 3 on a 404, and exits 1 on any other error.
set -uo pipefail

path="$1"
shift
errors="$(mktemp)"
trap 'rm -f "$errors"' EXIT

if output="$(gh api "$path" ${1:+--jq "$1"} 2>"$errors")"; then
  printf '%s\n' "$output"
  exit 0
fi
if grep -q "(HTTP 404)" "$errors"; then
  exit 3
fi
cat "$errors" >&2
exit 1
