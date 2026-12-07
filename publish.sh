#!/usr/bin/env bash
#
# publish.sh: publish the API (Webs/NashaFn to svnasha-fn) and the site (Webs/NashaSite to svnasha-swa).
#
#   ./publish.sh                  both: the API first, then the site
#   ./publish.sh api              build and test Nasha.sln, publish NashaFn, deploy it, confirm /api/health
#   ./publish.sh site             site checks and tests, build, upload, confirm the live site answers
#   ./publish.sh [api|site] --skip-checks   as above, without the site checks or the .NET tests
#
# Needs: az signed in with access to sub-free (Website Contributor on svnasha-fn for the API), the .NET SDK
# from global.json, zip; for the site, Node 24 (nvm), pnpm (corepack) and the SWA CLI.
# The API deploy uses your az sign-in's Entra token; the site's upload key is fetched for this run only.
# Neither is ever printed or stored.
set -euo pipefail

SUBSCRIPTION="sub-free"
RESOURCE_GROUP="svnasha-rg"
SITE_NAME="svnasha-swa"
FN_NAME="svnasha-fn"
LIVE_URL="https://www.sailingnasha.com/"
HEALTH_URL="https://www.sailingnasha.com/api/health"
HEALTH_WAIT_SECONDS=60

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SITE_DIR="$ROOT/Webs/NashaSite"
FN_PROJECT="$ROOT/Webs/NashaFn/NashaFn.csproj"

skip_checks=false
component=""
for arg in "$@"; do
  case "$arg" in
    api|site)
      if [ -n "$component" ]; then echo "Give at most one of: api, site (try --help)" >&2; exit 2; fi
      component="$arg" ;;
    --skip-checks) skip_checks=true ;;
    -h|--help) sed -n '2,13p' "$0"; exit 0 ;;
    *) echo "Unknown option: $arg (try --help)" >&2; exit 2 ;;
  esac
done
component="${component:-all}"

step() { printf '\n==> %s\n' "$*"; }

work_dir=""
cleanup() { if [ -n "$work_dir" ]; then rm -rf "$work_dir"; fi; }
trap cleanup EXIT

step "Checking the Azure sign-in"
if ! az account show --subscription "$SUBSCRIPTION" --query name -o tsv >/dev/null 2>&1; then
  echo "Not signed in to $SUBSCRIPTION. Run: az login" >&2
  exit 1
fi

publish_api() {
  cd "$ROOT"
  if [ "$skip_checks" = false ]; then
    step "Building and testing Nasha.sln"
    dotnet build Nasha.sln -m:1 -c Release
    dotnet test Nasha.sln -m:1 -c Release --no-build
  fi

  step "Publishing NashaFn"
  work_dir="$(mktemp -d)"
  dotnet publish "$FN_PROJECT" -m:1 -c Release -o "$work_dir/app"
  # Zip from inside the folder so host.json sits at the root and the hidden .azurefunctions folder is kept.
  (cd "$work_dir/app" && zip -qr "$work_dir/nashafn.zip" .)

  # On Flex, az always deploys with an Entra token (one deploy to /api/publish), so SCM basic auth stays off.
  step "Deploying to $FN_NAME"
  az functionapp deployment source config-zip \
    --name "$FN_NAME" --resource-group "$RESOURCE_GROUP" --subscription "$SUBSCRIPTION" \
    --src "$work_dir/nashafn.zip"

  step "Checking $HEALTH_URL"
  local deadline=$((SECONDS + HEALTH_WAIT_SECONDS)) attempt=0 status
  while [ "$SECONDS" -lt "$deadline" ]; do
    attempt=$((attempt + 1))
    status="$(curl -s --max-time 10 -o "$work_dir/health.json" -w '%{http_code}' "$HEALTH_URL" || true)"
    if [ "$status" = "200" ] && grep -Eq '"status"[[:space:]]*:[[:space:]]*"ok"' "$work_dir/health.json"; then
      echo "Healthy: $(cat "$work_dir/health.json")"
      return 0
    fi
    echo "Attempt $attempt: $status"
    sleep 5
  done
  echo "Deployed, but $HEALTH_URL didn't return 200 with status ok within ${HEALTH_WAIT_SECONDS}s." >&2
  echo "Check that $SITE_NAME is linked to $FN_NAME, and the app's logs in Application Insights." >&2
  exit 1
}

publish_site() {
  # Astro needs Node 22+; use nvm's Node 24 when the shell's default is older.
  local node_major nvm_node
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
  local status
  status="$(curl -s -o /dev/null -w '%{http_code}' "$LIVE_URL" || true)"
  if [ "$status" = "200" ]; then
    echo "Live: $LIVE_URL ($status)"
  else
    echo "Uploaded, but $LIVE_URL answered '$status'. DNS or the certificate may still be settling." >&2
    exit 1
  fi
}

case "$component" in
  api) publish_api ;;
  site) publish_site ;;
  all) publish_api; publish_site ;;
esac
