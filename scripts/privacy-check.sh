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
# Matches are reported by file and line only (and matching paths are omitted in non-interactive
# or CI --all runs), so the terms never appear in logs.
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
  tr '\000' '\n' < "$1" | tr '/._-' '    ' | tr -s ' '
  tr '\000' '\n' < "$1" \
    | sed -e 's/\([a-z0-9]\)\([A-Z]\)/\1 \2/g' \
          -e 's/\([A-Z]\)\([A-Z][a-z]\)/\1 \2/g' \
          -e 's/\([A-Za-z]\)\([0-9]\)/\1 \2/g' \
          -e 's/\([0-9]\)\([A-Za-z]\)/\1 \2/g' \
    | tr '/._-' '    ' | tr -s ' '
}
EOF
. "$work/expand.sh"

path_terms="$work/path-terms"
: > "$path_terms"
if [ -s "$terms" ]; then
  expand_paths "$terms" | sed 's/^[[:space:]]*//; s/[[:space:]]*$//' | grep -v '^$' | sort -u > "$path_terms" || true
fi

check_paths=0
if [ -s "$path_terms" ] && [ -s "$work/files" ] && expand_paths "$work/files" | grep -q -i -w -F -f "$path_terms"; then
  check_paths=1
fi

redact_paths=0
if [ "$mode" = "--all" ] && { [ ! -t 1 ] || [ -n "${CI:-}" ]; }; then
  redact_paths=1
fi

if [ -s "$work/files" ]; then
  xargs -0 sh -eu -c '
    mode=$1; work=$2; terms=$3; path_terms=$4; secrets=$5; check_paths=$6; redact_paths=$7; shift 7
    . "$work/expand.sh"
    for path do
      case "$path" in
        scripts/privacy-check.sh) continue ;;
      esac

      redact_path=0
      if [ "$check_paths" -ne 0 ]; then
        printf "%s\n" "$path" > "$work/path"
        if expand_paths "$work/path" | grep -q -i -w -F -f "$path_terms"; then
          if [ "$redact_paths" -ne 0 ]; then
            printf "privacy-check: a tracked file'\''s path contains a deny-listed term; run this script locally to see which\n"
            redact_path=1
          else
            printf "privacy-check: %s: file path contains a deny-listed term\n" "$path"
          fi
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
        if [ "$redact_path" -ne 0 ]; then
          printf "privacy-check: a tracked file (line %s) looks like a secret or key\n" "$line"
        else
          printf "privacy-check: %s:%s looks like a secret or key\n" "$path" "$line"
        fi
        : > "$work/found"
      done
      if [ -s "$terms" ]; then
        for line in $(grep -n -I -i -w -F -f "$terms" "$work/content" | cut -d: -f1); do
          if [ "$redact_path" -ne 0 ]; then
            printf "privacy-check: a tracked file (line %s) contains a deny-listed term\n" "$line"
          else
            printf "privacy-check: %s:%s contains a deny-listed term\n" "$path" "$line"
          fi
          : > "$work/found"
        done
      fi
    done
  ' _ "$mode" "$work" "$terms" "$path_terms" "$secrets" "$check_paths" "$redact_paths" < "$work/files"
fi

if [ -e "$work/found" ]; then
  echo "privacy-check: blocked. Remove the private content, then try again." >&2
  exit 1
fi

if [ ! -s "$terms" ]; then
  echo "privacy-check: no deny-list found (.privacy/denylist.txt or PRIVACY_DENYLIST); checked for secrets only." >&2
fi
