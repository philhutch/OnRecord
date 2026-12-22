#!/usr/bin/env bash
# Tests the release shell scripts against a stubbed gh, so no network is needed. Each case lists the API answers by
# path; any path not listed answers 404.
#   scripts/release/test-scripts.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
stub="$(mktemp -d)"
trap 'rm -rf "$stub"' EXIT
failures=0

# The stub answers `gh api <path> [--jq <filter>]` from $STUB_DIR/<path with / as _>: the first line is the HTTP
# status, the rest the body. Errors print a JSON body to stdout and gh's error line to stderr, as gh does.
cat > "$stub/gh" <<'STUB'
#!/usr/bin/env bash
path="$2"
file="$STUB_DIR/${path//\//_}"
if [ -f "$file" ]; then status="$(head -n 1 "$file")"; body="$(tail -n +2 "$file")"; else status=404; body=""; fi
if [ "$status" = 200 ]; then
  if [ "${3:-}" = "--jq" ]; then printf '%s' "$body" | jq -r "$4"; else printf '%s\n' "$body"; fi
  exit 0
fi
printf '{"message":"error","status":"%s"}' "$status"
echo "gh: error (HTTP $status)" >&2
exit 1
STUB
chmod +x "$stub/gh"
export PATH="$stub:$PATH"

answers() { # reset, then <path> <status> <body> ...
  export STUB_DIR="$stub/answers"
  rm -rf "$STUB_DIR" && mkdir -p "$STUB_DIR"
  while [ "$#" -ge 3 ]; do
    printf '%s\n%s' "$2" "$3" > "$STUB_DIR/${1//\//_}"
    shift 3
  done
}

expect() { # <name> <expected exit> <expected output> <command...>
  local name="$1" want_status="$2" want_output="$3"
  shift 3
  local output status
  output="$("$@" 2>/dev/null)"
  status=$?
  if [ "$status" != "$want_status" ] || [ "$output" != "$want_output" ]; then
    echo "FAIL $name: exit $status, output '$output' (expected exit $want_status, '$want_output')"
    failures=$((failures + 1))
  else
    echo "PASS $name"
  fi
}

R=repos/o/r
SHA=1111111111111111111111111111111111111111
OTHER=2222222222222222222222222222222222222222
ONE_DRAFT='[{"id":10,"draft":true,"prerelease":false},{"id":11,"draft":true,"prerelease":true},{"id":9,"draft":false,"prerelease":false}]'
TWO_DRAFTS='[{"id":10,"draft":true,"prerelease":false},{"id":12,"draft":true,"prerelease":false}]'
PREPARED='{"assets":[{"name":"notes.pdf"},{"name":"release-manifest.json"}]}'
UNPREPARED='{"assets":[{"name":"notes.pdf"}]}'

echo "gh-get.sh"
answers $R/releases/latest 200 '{"tag_name":"v0.1.1"}'
expect "found" 0 "v0.1.1" "$here/gh-get.sh" $R/releases/latest .tag_name
answers
expect "a 404 means none" 3 "" "$here/gh-get.sh" $R/releases/latest .tag_name
answers $R/releases/latest 503 ''
expect "a 503 is an error, not none" 1 "" "$here/gh-get.sh" $R/releases/latest .tag_name
answers $R/releases/latest 403 ''
expect "a 403 is an error, not none" 1 "" "$here/gh-get.sh" $R/releases/latest .tag_name

echo "previous-release.sh"
answers $R/releases/latest 200 '{"tag_name":"v0.1.1"}'
expect "the latest tag" 0 "v0.1.1" "$here/previous-release.sh" o/r
answers
expect "nothing published yet" 0 "" "$here/previous-release.sh" o/r
answers $R/releases/latest 503 ''
expect "a failed lookup stops" 1 "" "$here/previous-release.sh" o/r

echo "find-draft.sh"
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT"
expect "the one non-prerelease draft" 0 "10" "$here/find-draft.sh" o/r
answers "$R/releases?per_page=100" 200 "$TWO_DRAFTS"
expect "stops on two drafts" 1 "" "$here/find-draft.sh" o/r
answers "$R/releases?per_page=100" 200 '[{"id":9,"draft":false,"prerelease":false}]'
expect "no draft yet" 0 "" "$here/find-draft.sh" o/r
answers "$R/releases?per_page=100" 503 ''
expect "a failed lookup stops" 1 "" "$here/find-draft.sh" o/r

echo "draft-state.sh (Release drafter)"
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT" $R/releases/10 200 "$PREPARED" $R/releases/latest 200 '{"tag_name":"v0.1.1"}'
expect "a prepared draft is left alone" 0 $'prepared=true\nversion=' "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT" $R/releases/10 200 "$UNPREPARED" $R/releases/latest 200 '{"tag_name":"v0.1.1"}'
expect "an unprepared draft is updated" 0 $'prepared=false\nversion=' "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 200 '[]'
expect "first draft starts at 0.1.0" 0 $'prepared=false\nversion=0.1.0' "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT" $R/releases/10 503 '' $R/releases/latest 200 '{"tag_name":"v0.1.1"}'
expect "a failed draft lookup stops" 1 "" "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 200 "$TWO_DRAFTS"
expect "two drafts stop" 1 "" "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 503 ''
expect "a failed list stops" 1 "" "$here/draft-state.sh" o/r
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT" $R/releases/10 200 "$UNPREPARED" $R/releases/latest 503 ''
expect "a failed latest-release lookup stops" 1 "" "$here/draft-state.sh" o/r

echo "check-tag.sh (Prepare release)"
answers
expect "a new tag is free" 0 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/releases/tags/v0.2.0 200 '{"id":5}'
expect "a published version stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/releases/tags/v0.2.0 503 ''
expect "a failed published check stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 200 "{\"object\":{\"type\":\"commit\",\"sha\":\"$SHA\"}}"
expect "a lightweight tag at the commit" 0 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 200 "{\"object\":{\"type\":\"commit\",\"sha\":\"$OTHER\"}}"
expect "a lightweight tag elsewhere stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 200 '{"object":{"type":"tag","sha":"abc"}}' $R/git/tags/abc 200 "{\"object\":{\"type\":\"commit\",\"sha\":\"$SHA\"}}"
expect "an annotated tag at the commit" 0 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 200 '{"object":{"type":"tag","sha":"abc"}}' $R/git/tags/abc 200 "{\"object\":{\"type\":\"commit\",\"sha\":\"$OTHER\"}}"
expect "an annotated tag elsewhere stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 200 '{"object":{"type":"tag","sha":"abc"}}' $R/git/tags/abc 503 ''
expect "a failed annotated-tag lookup stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA
answers $R/git/ref/tags/v0.2.0 503 ''
expect "a failed tag lookup stops" 1 "" "$here/check-tag.sh" o/r v0.2.0 $SHA

echo "check-draft.sh (Prepare release)"
answers $R/releases/10 200 "{\"draft\":true,\"tag_name\":\"v0.2.0\",\"target_commitish\":\"$SHA\"}"
expect "the tag and commit expected" 0 "" "$here/check-draft.sh" o/r 10 v0.2.0 $SHA
answers $R/releases/10 200 "{\"draft\":true,\"tag_name\":\"untagged-72bdb6\",\"target_commitish\":\"$SHA\"}"
expect "a dropped tag stops" 1 "" "$here/check-draft.sh" o/r 10 v0.2.0 $SHA
answers $R/releases/10 200 '{"draft":true,"tag_name":"v0.2.0","target_commitish":"main"}'
expect "a branch instead of the commit stops" 1 "" "$here/check-draft.sh" o/r 10 v0.2.0 $SHA
answers $R/releases/10 200 "{\"draft\":false,\"tag_name\":\"v0.2.0\",\"target_commitish\":\"$SHA\"}"
expect "a published release stops" 1 "" "$here/check-draft.sh" o/r 10 v0.2.0 $SHA
answers $R/releases/10 503 ''
expect "a failed lookup stops" 1 "" "$here/check-draft.sh" o/r 10 v0.2.0 $SHA

echo "the workflow's own draft lookup"
# The same lines as the pre-flight step in release.yml: a failure must stop it, not write draft=.
preflight_draft() {
  set -euo pipefail
  GITHUB_OUTPUT="$stub/output"
  : > "$GITHUB_OUTPUT"
  draft="$("$here/find-draft.sh" o/r)"
  echo "draft=$draft" >> "$GITHUB_OUTPUT"
  cat "$GITHUB_OUTPUT"
}
answers "$R/releases?per_page=100" 200 "$ONE_DRAFT"
expect "one draft is written out" 0 "draft=10" bash -c "$(declare -f preflight_draft); here='$here' stub='$stub' preflight_draft"
answers "$R/releases?per_page=100" 200 "$TWO_DRAFTS"
expect "two drafts stop the step" 1 "" bash -c "$(declare -f preflight_draft); here='$here' stub='$stub' preflight_draft"
answers "$R/releases?per_page=100" 503 ''
expect "a failed lookup stops the step" 1 "" bash -c "$(declare -f preflight_draft); here='$here' stub='$stub' preflight_draft"

if [ "$failures" != 0 ]; then
  echo "$failures script test(s) failed."
  exit 1
fi
echo "All script tests passed."
