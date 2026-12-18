#!/usr/bin/env bash
# Unpacks the released tools and runs them on a knowledge folder: build the site, then the tier 1 evals.
#   scripts/release/smoke-test.sh <folder with the .tar.gz assets> <knowledge folder> <eval suite>
set -euo pipefail

assets="$1" knowledge="$2" suite="$3"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

for tool in onrecord-site onrecord-eval; do
  tar -xzf "$assets/$tool-linux-x64.tar.gz" -C "$work"
  test -x "$work/$tool"
done

"$work/onrecord-site" --knowledge "$knowledge" --out "$work/site" > /dev/null
for page in index.html resume/index.html overview.json; do
  test -s "$work/site/$page" || { echo "error: the site build didn't write $page" >&2; exit 1; }
done
"$work/onrecord-eval" --knowledge "$knowledge" --suite "$suite" | tail -n 2
echo "Both tools work."
