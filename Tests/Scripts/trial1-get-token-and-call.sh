#!/usr/bin/env bash
# Trial 1 (docs/architecture/boat/boat-checkin.md section 2): sign in as a throwaway boat gateway with a certificate credential
# (OAuth 2.0 client credentials) and call POST /api/boat/trial-echo through the Static Web Apps proxy.
#
# Everything secret stays in $TRIAL_DIR (outside the repo): the private key, the assertion, the token.
#
#   Tests/Scripts/trial1-get-token-and-call.sh make-cert           # once: key + self-signed cert; prints the public cert for Bicep
#   Tests/Scripts/trial1-get-token-and-call.sh token               # gets an access token from Entra
#   Tests/Scripts/trial1-get-token-and-call.sh call                # token, then the trial calls (what to expect: docs/guides/dev-setup.md section 5b)
#   Tests/Scripts/trial1-get-token-and-call.sh clean               # deletes $TRIAL_DIR
#
# token and call need NASHA_BOAT_TENANT_ID, NASHA_BOAT_API_CLIENT_ID and NASHA_BOAT_GATEWAY_CLIENT_ID
# (the outputs of Infra/entra/boatIdentity.bicep).
set -euo pipefail

TRIAL_DIR="${TRIAL_DIR:-/private/tmp/claude-501/trial1}"
SITE="${NASHA_SITE:-https://www.sailingnasha.com}"
FN_HOST="${NASHA_FN_HOST:-https://svnasha-fn.azurewebsites.net}"
KEY="$TRIAL_DIR/gateway.key"
CERT="$TRIAL_DIR/gateway.crt"
TOKEN_FILE="$TRIAL_DIR/access-token"

case "$TRIAL_DIR" in
  "$(git rev-parse --show-toplevel 2>/dev/null || echo /nonexistent)"*) echo "TRIAL_DIR must be outside the repo" >&2; exit 2 ;;
esac

b64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }

require() {
  for name in "$@"; do
    if [ -z "${!name:-}" ]; then echo "Set $name (an output of Infra/entra/boatIdentity.bicep)" >&2; exit 2; fi
  done
}

make_cert() {
  mkdir -p "$TRIAL_DIR"
  chmod 700 "$TRIAL_DIR"
  if [ -f "$KEY" ]; then echo "Reusing $KEY" >&2; else
    # 30 days: long enough for the trial, short enough that a forgotten credential dies on its own.
    openssl req -x509 -newkey rsa:2048 -sha256 -days 30 -nodes \
      -keyout "$KEY" -out "$CERT" -subj "/CN=svnasha-boat-gateway-trial1" 2>/dev/null
    chmod 600 "$KEY"
  fi
  echo "Public certificate (base64 DER) for boatIdentity.bicep's gatewayCertificate parameter:" >&2
  openssl x509 -in "$CERT" -outform DER | openssl base64 -A
  echo
}

# RFC 7523 client assertion, PS256 with x5t#S256, as Entra's certificate-credentials page specifies.
client_assertion() {
  local now thumbprint header payload signing_input signature
  now=$(date +%s)
  thumbprint=$(openssl x509 -in "$CERT" -outform DER | openssl dgst -sha256 -binary | b64url)
  header=$(printf '{"alg":"PS256","typ":"JWT","x5t#S256":"%s"}' "$thumbprint" | b64url)
  payload=$(printf '{"aud":"https://login.microsoftonline.com/%s/oauth2/v2.0/token","iss":"%s","sub":"%s","jti":"%s","nbf":%d,"iat":%d,"exp":%d}' \
    "$NASHA_BOAT_TENANT_ID" "$NASHA_BOAT_GATEWAY_CLIENT_ID" "$NASHA_BOAT_GATEWAY_CLIENT_ID" \
    "$(uuidgen | tr 'A-Z' 'a-z')" "$now" "$now" "$((now + 300))" | b64url)
  signing_input="$header.$payload"
  signature=$(printf '%s' "$signing_input" | openssl dgst -sha256 -sign "$KEY" \
    -sigopt rsa_padding_mode:pss -sigopt rsa_pss_saltlen:32 -binary | b64url)
  printf '%s.%s' "$signing_input" "$signature"
}

get_token() {
  require NASHA_BOAT_TENANT_ID NASHA_BOAT_API_CLIENT_ID NASHA_BOAT_GATEWAY_CLIENT_ID
  [ -f "$KEY" ] || { echo "Run make-cert first" >&2; exit 2; }
  local response
  response=$(curl -sS -X POST "https://login.microsoftonline.com/$NASHA_BOAT_TENANT_ID/oauth2/v2.0/token" \
    --data-urlencode "client_id=$NASHA_BOAT_GATEWAY_CLIENT_ID" \
    --data-urlencode "scope=$NASHA_BOAT_API_CLIENT_ID/.default" \
    --data-urlencode "grant_type=client_credentials" \
    --data-urlencode "client_assertion_type=urn:ietf:params:oauth:client-assertion-type:jwt-bearer" \
    --data-urlencode "client_assertion=$(client_assertion)")
  if ! printf '%s' "$response" | python3 -c 'import json,sys; t=json.load(sys.stdin)["access_token"]; open(sys.argv[1],"w").write(t)' "$TOKEN_FILE" 2>/dev/null; then
    echo "Entra refused the request:" >&2
    printf '%s\n' "$response" | python3 -m json.tool >&2 || printf '%s\n' "$response" >&2
    exit 1
  fi
  chmod 600 "$TOKEN_FILE"
  # Claims only (no signature): shows aud, iss, roles, azp and the lifetime Entra chose (question 3).
  printf '%s' "$response" | python3 -c 'import json,sys; r=json.load(sys.stdin); print("expires_in:", r.get("expires_in"), " refresh_in:", r.get("refresh_in", "(none)"))'
  cut -d. -f2 "$TOKEN_FILE" | tr '_-' '/+' | python3 -c 'import base64,json,sys; s=sys.stdin.read().strip(); s+="="*(-len(s)%4); c=json.loads(base64.b64decode(s)); print(json.dumps({k:c.get(k) for k in ("iss","aud","azp","roles","ver","idtyp","iat","nbf","exp")}, indent=2))'
}

call() {
  local label=$1 url=$2; shift 2
  printf '\n== %s\n' "$label"
  curl -sS -o "$TRIAL_DIR/body" -w 'HTTP %{http_code} in %{time_total}s\n' "$url" --data '' "$@" || true
  head -c 600 "$TRIAL_DIR/body"; echo
}

run_calls() {
  get_token
  local token
  token=$(cat "$TOKEN_FILE")
  call "1. Authorization header, through the site"         "$SITE/api/boat/trial-echo" -H "Authorization: Bearer $token"
  call "2. X-Boat-Authorization header, through the site"  "$SITE/api/boat/trial-echo" -H "X-Boat-Authorization: Bearer $token"
  call "3. Both headers, through the site"                 "$SITE/api/boat/trial-echo" -H "Authorization: Bearer $token" -H "X-Boat-Authorization: Bearer $token"
  call "4. No token, through the site (expect 403)"        "$SITE/api/boat/trial-echo"
  call "5. Tampered token, through the site (expect 403)"  "$SITE/api/boat/trial-echo" -H "X-Boat-Authorization: Bearer ${token%?}x"
  call "6. Straight to svnasha-fn (expect 401 from the SWA-linked auth)" "$FN_HOST/api/boat/trial-echo" -H "Authorization: Bearer $token"
  printf '\n== 7. Health through the site still works (expect 200)\n'
  curl -sS -w '\nHTTP %{http_code}\n' "$SITE/api/health" || true
}

case "${1:-}" in
  make-cert) make_cert ;;
  token) get_token ;;
  call) run_calls ;;
  clean) rm -rf "$TRIAL_DIR"; echo "Removed $TRIAL_DIR" ;;
  *) sed -n '2,15p' "$0"; exit 2 ;;
esac
