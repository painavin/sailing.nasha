#!/usr/bin/env bash
#
# check-live-auth.sh: prove production refuses a forged identity (trial 2, tests 7 and 8).
#
#   scripts/check-live-auth.sh
#
# 1. A direct call to svnasha-fn with a forged x-ms-client-principal must get 401: only traffic proxied
#    through the linked static web app may reach the Functions app.
# 2. The same forged header sent through www must not be believed: /api/me must not report owner.
# CI runs it after every API deploy; run it by hand after every Infra deploy (docs/runbooks/deploy.md).
# Calls production, so `scripts/check.sh live` runs it only when asked.
set -euo pipefail

fn_url="${NASHA_FN_URL:-https://svnasha-fn.azurewebsites.net}/api/me"
site_url="${NASHA_SITE_URL:-https://www.sailingnasha.com}/api/me"

# A made-up Owner principal: a test value, not a secret. The GUID is not a real account.
forged_json='{"identityProvider":"entra","userId":"00000000-0000-4000-8000-00000000f0a6","userDetails":"00000000-0000-4000-8000-00000000f0a6","userRoles":["anonymous","authenticated","owner"]}'
forged="$(printf '%s' "$forged_json" | base64 | tr -d '\n')"
body="$(mktemp)"
trap 'rm -f "$body"' EXIT

status="$(curl -s --max-time 15 -o "$body" -w '%{http_code}' -H "x-ms-client-principal: $forged" "$fn_url" || true)"
if [ "$status" != "401" ]; then
  echo "::error::Direct call to $fn_url with a forged principal returned $status, not 401. The Functions app is reachable without the static web app: stop and fix before serving any role-protected data." >&2
  head -c 500 "$body" >&2 || true
  exit 1
fi
echo "Direct call refused: $fn_url returned 401."

status="$(curl -s --max-time 15 -o "$body" -w '%{http_code}' -H "x-ms-client-principal: $forged" "$site_url" || true)"
if grep -Eq '"owner"' "$body"; then
  echo "::error::$site_url believed a forged principal sent by the client (status $status): Static Web Apps did not replace the header. Stop and fix before serving any role-protected data." >&2
  head -c 500 "$body" >&2 || true
  exit 1
fi
echo "Forged header through the site not believed: $site_url returned $status without owner."
