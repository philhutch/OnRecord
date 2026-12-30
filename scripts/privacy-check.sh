#!/bin/sh
# Blocks commits that contain secrets or private terms.
#
#   scripts/privacy-check.sh          check the files staged for commit (the pre-commit hook)
#   scripts/privacy-check.sh --all    check every tracked file (CI)
#
# Private terms (names of real people, employers' clients, anything that must never be
# published) come from two places, so the list itself is never committed:
#   .privacy/denylist.txt      local file, git-ignored, one term per line, '#' for comments
#   PRIVACY_DENYLIST           environment variable, one term per line (a CI secret)
# Matches are reported by file and line only, so the terms never appear in logs.
set -eu

mode=${1:-staged}
root=$(git rev-parse --show-toplevel)
cd "$root"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
terms="$work/terms"
: > "$terms"
# Windows line endings are stripped, or every term would end in a carriage return and never match.
if [ -f .privacy/denylist.txt ]; then
  tr -d '\r' < .privacy/denylist.txt | grep -v -e '^[[:space:]]*#' -e '^[[:space:]]*$' >> "$terms" || true
fi
if [ -n "${PRIVACY_DENYLIST:-}" ]; then
  printf '%s\n' "$PRIVACY_DENYLIST" | tr -d '\r' | grep -v -e '^[[:space:]]*#' -e '^[[:space:]]*$' >> "$terms" || true
fi

secrets='sk-ant-[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|AKIA[0-9A-Z]{16}|AccountKey=[A-Za-z0-9+/=]{20,}|SharedAccessSignature=|-----BEGIN [A-Z ]*PRIVATE KEY-----'

if [ "$mode" = "--all" ]; then
  git ls-files -z > "$work/files"
else
  git diff --cached --name-only --diff-filter=ACMR -z > "$work/files"
fi

cat <<'EOF' > "$work/expand.sh"
expand_paths() {
  tr '\000' '\n' < "$1"
  tr '\000' '\n' < "$1" | tr '/._-' '    '
  tr '\000' '\n' < "$1" | sed -e 's/\([a-z0-9]\)\([A-Z]\)/\1 \2/g' -e 's/\([A-Z]\)\([A-Z][a-z]\)/\1 \2/g' | tr '/._-' '    '
}
EOF
. "$work/expand.sh"

check_paths=0
if [ -s "$terms" ] && [ -s "$work/files" ] && expand_paths "$work/files" | grep -q -i -w -F -f "$terms"; then
  check_paths=1
fi

if [ -s "$work/files" ]; then
  xargs -0 sh -eu -c '
    mode=$1; work=$2; terms=$3; secrets=$4; check_paths=$5; shift 5
    . "$work/expand.sh"
    for path do
      case "$path" in
        scripts/privacy-check.sh) continue ;;
      esac

      if [ "$check_paths" -ne 0 ]; then
        printf "%s\n" "$path" > "$work/path"
        if expand_paths "$work/path" | grep -q -i -w -F -f "$terms"; then
          printf "privacy-check: %s: file path contains a deny-listed term\n" "$path"
          : > "$work/found"
        fi
      fi

      if [ "$mode" = "--all" ]; then
        [ -f "$path" ] || continue
        cp -- "$path" "$work/content"
      else
        git show ":$path" > "$work/content" 2>/dev/null || continue
      fi

      for line in $(grep -n -I -E "$secrets" "$work/content" | cut -d: -f1); do
        printf "privacy-check: %s:%s looks like a secret or key\n" "$path" "$line"
        : > "$work/found"
      done
      if [ -s "$terms" ]; then
        for line in $(grep -n -I -i -w -F -f "$terms" "$work/content" | cut -d: -f1); do
          printf "privacy-check: %s:%s contains a deny-listed term\n" "$path" "$line"
          : > "$work/found"
        done
      fi
    done
  ' _ "$mode" "$work" "$terms" "$secrets" "$check_paths" < "$work/files"
fi

if [ -e "$work/found" ]; then
  echo "privacy-check: blocked. Remove the private content, then try again." >&2
  exit 1
fi

if [ ! -s "$terms" ]; then
  echo "privacy-check: no deny-list found (.privacy/denylist.txt or PRIVACY_DENYLIST); checked for secrets only." >&2
fi
