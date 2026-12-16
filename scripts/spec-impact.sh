#!/usr/bin/env bash
#
# spec-impact.sh: list the tests that probably cover a change to the site, so they are run first.
#
#   scripts/spec-impact.sh --staged          files staged for commit
#   scripts/spec-impact.sh --commit <rev>    files a commit changed (default HEAD)
#   scripts/spec-impact.sh <file>...         the files named (changed text is taken from `git diff HEAD`)
#
# For each changed file under Webs/NashaSite/src it greps e2e/, Tests/NashaSite.Tests/unit/**/*.test.* and dist-tests/ for:
#   route     the page URL of src/pages/** (e.g. '/admin/')
#   name      the file's name and its folder (e.g. 'LogbookHome', 'components/admin/settings')
#   text      quoted strings and JSX text of 12+ characters on the changed lines
#   api       '/api/...' paths on the changed lines
#
# Limits: grep, not analysis. It misses a test that reaches the change only through another component,
# a shared helper, a style or a text built at run time; it can list a test that merely shares a word.
# Treat the list as "run these first", not as "these are all". The full run is still scripts/check.sh.
# Run the listed specs: NASHA_E2E_SERVERLESS=1 pnpm exec playwright test <spec files> (docs/guides/e2e-specs.md).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SITE="Webs/NashaSite"
SITE_TESTS="Tests/NashaSite.Tests"
cd "$ROOT"

mode=files
rev=HEAD
files=()
while [ $# -gt 0 ]; do
  case "$1" in
    --staged) mode=staged ;;
    --commit) mode=commit; rev="${2:-HEAD}"; shift ;;
    -h|--help) sed -n '2,19p' "${BASH_SOURCE[0]}"; exit 0 ;;
    *) files+=("$1") ;;
  esac
  shift
done

diff_of() {
  case "$mode" in
    staged) git diff --cached -U0 -- "$1" ;;
    commit) git diff -U0 "$rev~1" "$rev" -- "$1" ;;
    *) git diff -U0 HEAD -- "$1" ;;
  esac
}

case "$mode" in
  staged) while IFS= read -r line; do files+=("$line"); done < <(git diff --cached --name-only) ;;
  commit) while IFS= read -r line; do files+=("$line"); done < <(git diff --name-only "$rev~1" "$rev") ;;
esac

# Every test file that could reference the change.
tests=()
while IFS= read -r line; do tests+=("$line"); done < <(
  { ls "$SITE_TESTS"/e2e/*.ts "$SITE_TESTS"/dist-tests/*.ts 2>/dev/null
    find "$SITE_TESTS/unit" -name '*.test.*' 2>/dev/null; } | sort -u
)

terms=()   # "kind<TAB>term"
add_term() { terms+=("$1"$'\t'"$2"); }

for file in ${files[@]+"${files[@]}"}; do
  case "$file" in "$SITE"/src/*) ;; *) continue ;; esac
  rel="${file#"$SITE"/src/}"
  base="$(basename "$file")"; base="${base%.*}"; base="${base%.d}"
  dir="$(dirname "$rel")"

  case "$rel" in
    pages/*.astro)
      route="/${rel#pages/}"; route="${route%.astro}"; route="${route%index}"
      [ "$route" = "" ] && route="/"
      case "$route" in */) ;; *) route="$route/" ;; esac
      add_term route "'$route'" ;;
  esac
  # Generic names would match half the tests.
  case "$base" in index|fixtures|types|client|schema|model|session|constants|utils|helpers) ;; *) add_term name "$base" ;; esac
  case "$dir" in components/*) add_term name "$dir" ;; esac

  [ -f "$file" ] || [ "$mode" != files ] || continue
  # Text on changed lines: quoted strings and JSX/HTML text, 12+ characters, no template holes.
  while IFS= read -r text; do
    [ -n "$text" ] && add_term text "$text"
  done < <(diff_of "$file" | grep -E '^[+-][^+-]' | grep -oE "(['\"\`])[^'\"\`\$]{12,}\\1|>[^<>{}\$]{12,}<" 2>/dev/null \
            | sed -E "s/^['\"\`>]//; s/['\"\`<]\$//" | sort -u | head -40)
  while IFS= read -r api; do
    add_term api "$api"
  done < <(diff_of "$file" | grep -E '^[+-][^+-]' | grep -oE "/api/[A-Za-z0-9_/{}.-]*[A-Za-z0-9_-]" \
            | sed -E 's#/\{.*##' | sort -u | head -20)
done

if [ "${#terms[@]}" -eq 0 ]; then
  echo "No changed files under $SITE/src: nothing to match." >&2
  exit 0
fi

found=0
for test_file in "${tests[@]}"; do
  hits=()
  for entry in "${terms[@]}"; do
    kind="${entry%%$'\t'*}"; term="${entry#*$'\t'}"
    if grep -qF -- "$term" "$test_file" 2>/dev/null; then
      hits+=("$kind: $term")
    fi
  done
  if [ "${#hits[@]}" -gt 0 ]; then
    found=1
    printf '%s\n' "$test_file"
    printf '    %s\n' "${hits[@]}" | sort -u | head -8
  fi
done
[ "$found" -eq 1 ] || echo "No test mentions the changed routes, names, texts or API paths."
