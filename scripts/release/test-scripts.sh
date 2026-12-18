#!/usr/bin/env bash
# Tests gh-get.sh and find-draft.sh against a stubbed gh, so no network is needed.
#   scripts/release/test-scripts.sh
set -uo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
stub="$(mktemp -d)"
trap 'rm -rf "$stub"' EXIT
failures=0

# The stub answers like gh api: STUB_STATUS 0 prints STUB_BODY (through --jq when given), anything else prints
# gh's error line to stderr and exits 1.
cat > "$stub/gh" <<'STUB'
#!/usr/bin/env bash
case "${STUB_STATUS:-0}" in
  0)
    if [ "${3:-}" = "--jq" ]; then printf '%s' "$STUB_BODY" | jq -r "$4"; else printf '%s\n' "$STUB_BODY"; fi ;;
  404)
    printf '{"message":"Not Found","status":"404"}'
    echo "gh: Not Found (HTTP 404)" >&2
    exit 1 ;;
  *)
    printf '{"message":"Service Unavailable"}'
    echo "gh: Service Unavailable (HTTP $STUB_STATUS)" >&2
    exit 1 ;;
esac
STUB
chmod +x "$stub/gh"
export PATH="$stub:$PATH"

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

STUB_STATUS=0 STUB_BODY='{"tag_name":"v0.1.1"}' \
  expect "gh-get: found" 0 "v0.1.1" "$here/gh-get.sh" repos/o/r/releases/latest .tag_name
STUB_STATUS=404 STUB_BODY='' \
  expect "gh-get: a 404 means none" 3 "" "$here/gh-get.sh" repos/o/r/releases/latest .tag_name
STUB_STATUS=503 STUB_BODY='' \
  expect "gh-get: a 503 is an error, not none" 1 "" "$here/gh-get.sh" repos/o/r/releases/latest .tag_name
STUB_STATUS=403 STUB_BODY='' \
  expect "gh-get: a 403 is an error, not none" 1 "" "$here/gh-get.sh" repos/o/r/releases/latest .tag_name

releases='[{"id":10,"draft":true,"prerelease":false},{"id":11,"draft":true,"prerelease":true},{"id":9,"draft":false,"prerelease":false}]'
STUB_STATUS=0 STUB_BODY="$releases" \
  expect "find-draft: the one non-prerelease draft" 0 "10" "$here/find-draft.sh" o/r
STUB_STATUS=0 STUB_BODY='[{"id":10,"draft":true,"prerelease":false},{"id":12,"draft":true,"prerelease":false}]' \
  expect "find-draft: stops on two drafts" 1 "" "$here/find-draft.sh" o/r
STUB_STATUS=0 STUB_BODY='[{"id":9,"draft":false,"prerelease":false}]' \
  expect "find-draft: no draft yet" 0 "" "$here/find-draft.sh" o/r
STUB_STATUS=503 STUB_BODY='' \
  expect "find-draft: a failed lookup stops" 1 "" "$here/find-draft.sh" o/r

if [ "$failures" != 0 ]; then
  echo "$failures script test(s) failed."
  exit 1
fi
echo "All script tests passed."
