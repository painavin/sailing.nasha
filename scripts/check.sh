#!/usr/bin/env bash
#
# check.sh: run what CI runs (.github/workflows/ci.yml), in the same order, stopping at the first failure.
#
#   scripts/check.sh                    every CI job: dotnet, site, secrets
#   scripts/check.sh dotnet site        only the jobs named (any of: dotnet, site, secrets)
#   scripts/check.sh --skip-e2e         as above, without the Playwright tests; the summary says so
#                                       (the Playwright tests run on the preview server, or through the serverless
#                                       harness when no port can be opened; the log says which)
#   scripts/check.sh live               only when asked: production refuses a forged identity (calls production)
#
# Needs: the .NET SDK from global.json; Node from .nvmrc (nvm) and pnpm (corepack); Microsoft Edge for
# the end-to-end tests; gitleaks for the secret scan (brew install gitleaks).
# publish.sh sources this file, so a publish runs the same checks. Steps and gaps: docs/guides/dev-setup.md §4.
set -euo pipefail

CHECK_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CHECK_SITE_DIR="$CHECK_ROOT/Webs/NashaSite"
CHECK_SOLUTION="$CHECK_ROOT/Nasha.sln"

# The MSBuild server and worker nodes open sockets the Claude Code sandbox blocks (CLAUDE.md: -m:1);
# without this, restore can fail with "MSBuild server unavailable". CI is unaffected either way.
export DOTNET_CLI_USE_MSBUILD_SERVER=0

step() { printf '\n==> %s\n' "$*"; }

# Astro needs the Node in .nvmrc; Claude Code's shell and some terminals default to an older one.
use_site_node() {
  local wanted current nvm_node
  wanted="$(tr -d '[:space:]v' < "$CHECK_ROOT/.nvmrc")"
  current="$(node --version 2>/dev/null | sed -E 's/^v([0-9]+).*/\1/' || true)"
  if [ "$current" != "$wanted" ]; then
    nvm_node="$(ls -d "$HOME"/.nvm/versions/node/v"$wanted".* 2>/dev/null | sort -V | tail -1 || true)"
    if [ -z "$nvm_node" ]; then
      echo "Node $wanted is required (found ${current:-none}). Install it with: nvm install $wanted" >&2
      return 1
    fi
    export PATH="$nvm_node/bin:$PATH"
  fi
  export ASTRO_TELEMETRY_DISABLED=1
}

# A removed git worktree leaves links in node_modules that point into it. TypeScript then reads those packages' types as
# `any`, so lint passes here and fails in CI (the dark map's "unnecessary type assertion"). `pnpm install` doesn't repair
# them when the lockfile is unchanged, so a broken link means a fresh install.
drop_broken_node_modules() {
  local modules="$CHECK_SITE_DIR/node_modules" broken
  [ -d "$modules/.pnpm/node_modules" ] || return 0
  # `|| true`: head closes the pipe after one line, and find's SIGPIPE would end the script silently.
  broken="$(find "$modules/.pnpm/node_modules" "$modules" -maxdepth 2 -type l ! -exec test -e {} \; -print 2>/dev/null | head -1 || true)"
  if [ -n "$broken" ]; then
    step "site: node_modules has a broken link ($broken); removing it for a fresh install"
    rm -rf "$modules"
  fi
}

# An export archive holds exact positions, emails and money: none may be tracked by git
# (docs/architecture/export/export-and-backups.md section 8).
check_no_tracked_archive() {
  local file found=""
  step "export: no archive manifest is tracked by git"
  while IFS= read -r -d '' file; do
    if grep -q '"format"[[:space:]]*:[[:space:]]*"nasha-export"' "$CHECK_ROOT/$file" 2>/dev/null; then
      found+="  $file"$'\n'
    fi
  done < <(git -C "$CHECK_ROOT" ls-files -z -- '*manifest.json')
  if [ -n "$found" ]; then
    printf 'An export archive is tracked by git; remove it (git rm --cached) and never commit one:\n%s' "$found" >&2
    return 1
  fi
}

# CI job `dotnet`.
check_dotnet() {
  cd "$CHECK_ROOT"
  check_no_tracked_archive
  step "dotnet: restore"
  dotnet restore "$CHECK_SOLUTION" -m:1
  step "dotnet: build (Release)"
  dotnet build "$CHECK_SOLUTION" -m:1 -c Release --no-restore
  step "dotnet: test (Release)"
  dotnet test "$CHECK_SOLUTION" -m:1 -c Release --no-build
  step "dotnet: tool restore"
  dotnet tool restore
  step "dotnet: format check (CSharpier owns layout)"
  dotnet csharpier check .
  step "dotnet: style and analyzer check"
  dotnet format style "$CHECK_SOLUTION" --verify-no-changes --no-restore
  dotnet format analyzers "$CHECK_SOLUTION" --verify-no-changes --no-restore
}

# CI jobs `site` and `e2e` (CI runs the end-to-end tests in their own job). CI sets CI=true, which makes Vitest and Playwright reject `.only`; the flags do the same here.
check_site() {
  local skip_e2e="${1:-false}"
  use_site_node
  cd "$CHECK_SITE_DIR"
  drop_broken_node_modules
  step "site: install (frozen lockfile, Node $(node --version))"
  pnpm install --frozen-lockfile
  step "site: generated API types match openapi.json"
  pnpm api:types:check
  step "site: type check"
  pnpm check
  step "site: lint"
  pnpm lint
  step "site: format check"
  pnpm format:check
  step "site: unit tests"
  pnpm test --allowOnly=false
  step "site: build"
  pnpm build
  step "site: built-page checks"
  pnpm test:dist --allowOnly=false
  if [ "$skip_e2e" = true ]; then
    step "site: end-to-end tests SKIPPED (--skip-e2e)"
  else
    run_e2e
  fi
}

# Only the end-to-end tests, against the dist/ already built (CI's `e2e` job builds its own first).
check_e2e() {
  use_site_node
  cd "$CHECK_SITE_DIR"
  if [ ! -d dist ]; then echo "No dist/: run 'pnpm build' in Webs/NashaSite first." >&2; return 1; fi
  run_e2e
}

run_e2e() {
  choose_e2e_mode
  step "site: end-to-end tests, $E2E_MODE"
  # A preview server left in the background by an earlier run would serve an old dist/ (Astro 7 backgrounds it).
  if [ "$E2E_MODE" = "preview server" ]; then pnpm exec astro preview stop >/dev/null 2>&1 || true; fi
  pnpm test:e2e --forbid-only
}

# The preview server when a port can be opened (CI, a normal terminal); otherwise, as in the Claude sandbox,
# the serverless harness that serves dist/ through Playwright (docs/guides/dev-setup.md §4). Sets E2E_MODE.
choose_e2e_mode() {
  if [ -n "${E2E_BASE_URL:-}" ]; then
    E2E_MODE="against $E2E_BASE_URL"
  elif [ "${NASHA_E2E_SERVERLESS:-}" = 1 ]; then
    E2E_MODE="serverless harness (forced)"
  elif [ "${NASHA_E2E_SERVERLESS:-}" != 0 ] && ! node -e "require('net').createServer().listen(0,'127.0.0.1',function(){this.close()}).on('error',()=>process.exit(1))" 2>/dev/null; then
    export NASHA_E2E_SERVERLESS=1
    E2E_MODE="serverless harness (no port can be opened here, so no preview server)"
  else
    E2E_MODE="preview server"
  fi
}

# CI job `secrets`, with the gitleaks version CI pins (read from ci.yml so it lives in one place).
check_secrets() {
  local pinned installed
  cd "$CHECK_ROOT"
  step "secrets: gitleaks over the git history"
  if ! command -v gitleaks >/dev/null 2>&1; then
    echo "gitleaks isn't installed. Install it (brew install gitleaks), or leave this job out: scripts/check.sh dotnet site" >&2
    return 1
  fi
  pinned="$(sed -nE 's/^[[:space:]]*GITLEAKS_VERSION:[[:space:]]*([0-9.]+).*/\1/p' .github/workflows/ci.yml)"
  installed="$(gitleaks version 2>/dev/null | sed -E 's/^v//')"
  if [ -n "$pinned" ] && [ "$installed" != "$pinned" ]; then
    echo "Note: gitleaks $installed here, CI pins $pinned; the rule sets may differ." >&2
  fi
  gitleaks git --config .gitleaks.toml --redact --verbose --exit-code 1 .
  # CI only sees commits; also scan what's staged and unstaged, so a secret is caught before it's committed.
  step "secrets: gitleaks over uncommitted changes"
  gitleaks git --pre-commit --config .gitleaks.toml --redact --verbose --exit-code 1 .
  gitleaks git --pre-commit --staged --config .gitleaks.toml --redact --verbose --exit-code 1 .
}

check_main() {
  local jobs=() skip_e2e=false arg
  for arg in "$@"; do
    case "$arg" in
      dotnet|site|e2e|secrets|live) jobs+=("$arg") ;;
      --skip-e2e) skip_e2e=true ;;
      -h|--help) sed -n '2,14p' "${BASH_SOURCE[0]}"; return 0 ;;
      *) echo "Unknown option: $arg (try --help)" >&2; return 2 ;;
    esac
  done
  if [ "${#jobs[@]}" -eq 0 ]; then jobs=(dotnet site secrets); fi

  # CI checks out the commit, so files that aren't committed are tested here but not there.
  local uncommitted
  uncommitted="$(git -C "$CHECK_ROOT" status --porcelain)"
  if [ -n "$uncommitted" ]; then
    printf 'Note: uncommitted changes are included here, but CI only sees what is committed:\n%s\n' "$uncommitted" >&2
  fi

  trap 'status=$?; if [ "$status" -ne 0 ]; then printf "\n==> FAILED in job %s (exit %s). Fix it before pushing: CI runs the same step.\n" "${CHECK_JOB:-setup}" "$status" >&2; fi' EXIT

  for CHECK_JOB in "${jobs[@]}"; do
    case "$CHECK_JOB" in
      dotnet) check_dotnet ;;
      site) check_site "$skip_e2e" ;;
      e2e) check_e2e ;;
      secrets) check_secrets ;;
      live) step "live: production refuses a forged identity"; "$CHECK_ROOT/scripts/check-live-auth.sh" ;;
    esac
  done

  local missing=()
  for arg in dotnet site secrets; do
    if [[ " ${jobs[*]} " != *" $arg "* ]]; then missing+=("$arg"); fi
  done
  if [ "$skip_e2e" = true ]; then missing+=("site end-to-end tests"); fi
  if [ "${#missing[@]}" -eq 0 ]; then
    step "PASSED: everything CI checks"
  else
    step "PASSED what ran. NOT RUN, so CI may still fail: ${missing[*]}"
  fi
  case "${E2E_MODE:-}" in
    serverless*) echo "Note: the end-to-end tests ran in the serverless harness, not on the preview server CI uses." ;;
  esac
}

# Run only when executed; publish.sh sources the functions above.
if [ "${BASH_SOURCE[0]}" = "$0" ]; then
  check_main "$@"
fi
