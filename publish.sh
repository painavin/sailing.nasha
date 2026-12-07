#!/usr/bin/env bash
#
# publish.sh: build Webs/NashaSite and publish it to the static web app (svnasha-swa).
#
#   ./publish.sh              checks, tests, build, upload, then confirm the live site answers
#   ./publish.sh --skip-checks   build and upload only
#
# Needs: az signed in with access to sub-free, Node 24 (nvm), pnpm (corepack), the SWA CLI.
# The upload key is fetched from Azure for this run only; it is never printed or stored.
set -euo pipefail

SUBSCRIPTION="sub-free"
RESOURCE_GROUP="svnasha-rg"
SITE_NAME="svnasha-swa"
LIVE_URL="https://www.sailingnasha.com/"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SITE_DIR="$ROOT/Webs/NashaSite"

skip_checks=false
for arg in "$@"; do
  case "$arg" in
    --skip-checks) skip_checks=true ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    *) echo "Unknown option: $arg (try --help)" >&2; exit 2 ;;
  esac
done

step() { printf '\n==> %s\n' "$*"; }

# Astro needs Node 22+; use nvm's Node 24 when the shell's default is older.
node_major="$(node --version 2>/dev/null | sed -E 's/^v([0-9]+).*/\1/' || echo 0)"
if [ "${node_major:-0}" -lt 24 ]; then
  nvm_node="$(ls -d "$HOME"/.nvm/versions/node/v24.* 2>/dev/null | sort -V | tail -1 || true)"
  if [ -z "$nvm_node" ]; then
    echo "Node 24 is required (found ${node_major:-none}). Install it with: nvm install 24" >&2
    exit 1
  fi
  export PATH="$nvm_node/bin:$PATH"
fi
export ASTRO_TELEMETRY_DISABLED=1

step "Checking the Azure sign-in"
if ! az account show --subscription "$SUBSCRIPTION" --query name -o tsv >/dev/null 2>&1; then
  echo "Not signed in to $SUBSCRIPTION. Run: az login" >&2
  exit 1
fi

step "Building the site (Node $(node --version))"
cd "$SITE_DIR"
pnpm install --frozen-lockfile
if [ "$skip_checks" = false ]; then
  pnpm check
  pnpm lint
  pnpm format:check
  pnpm test
fi
pnpm build

step "Uploading to $SITE_NAME"
SWA_CLI_DEPLOYMENT_TOKEN="$(az staticwebapp secrets list \
  --name "$SITE_NAME" --resource-group "$RESOURCE_GROUP" --subscription "$SUBSCRIPTION" \
  --query properties.apiKey -o tsv)"
export SWA_CLI_DEPLOYMENT_TOKEN
cd "$ROOT"
swa deploy "$SITE_DIR/dist" --env production --no-use-keychain
unset SWA_CLI_DEPLOYMENT_TOKEN

step "Checking $LIVE_URL"
status="$(curl -s -o /dev/null -w '%{http_code}' "$LIVE_URL" || true)"
if [ "$status" = "200" ]; then
  echo "Live: $LIVE_URL ($status)"
else
  echo "Uploaded, but $LIVE_URL answered '$status'. DNS or the certificate may still be settling." >&2
  exit 1
fi
