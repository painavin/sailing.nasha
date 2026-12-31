# Preview or run the production Bicep deployment (docs/guides/deploy.md).
#   scripts/deploy-infra.ps1            what-if only (changes nothing)
#   scripts/deploy-infra.ps1 -Create    asks for a typed "yes", then deploys
# Run it from the project root, in the same window each time (it sets the
# NASHA_* variables for this window only; nothing is saved to disk).
param(
  [switch]$Create
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$tmp = Join-Path $root '.nasha-data/tmp'
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

az account show --subscription sub-free --query id -o tsv 1>$null 2>$null
if ($LASTEXITCODE -ne 0) { Fail 'Not signed in. Run: az login' }

# Required.
$env:NASHA_DNS_SUBSCRIPTION_ID = (az account show --subscription sub-paid --query id -o tsv)
if (-not $env:NASHA_DNS_SUBSCRIPTION_ID) { Fail 'Could not read the sub-paid subscription id.' }

# The Owner's Entra object id in the tenant you are deploying to.
if (-not $env:NASHA_OWNER_OBJECT_ID) {
  $env:NASHA_OWNER_OBJECT_ID = (az ad signed-in-user show --query id -o tsv)
}

# Personal data: typed, never saved. Empty keeps the alerts and budget as they are.
# It is the Azure alert receiver (action group svnasha-alerts); svnasha.com and
# sailingnasha.com have no mailbox, so an address there is refused.
function Test-NoMailbox($address) {
  $domain = ($address -split '@')[-1].Trim().ToLowerInvariant()
  return $domain -match '(^|\.)(svnasha|sailingnasha)\.com$'
}
if (-not $env:NASHA_ALERT_EMAIL) {
  $env:NASHA_ALERT_EMAIL = Read-Host 'Alert email: the Azure alert receiver (action group svnasha-alerts), a real mailbox, not svnasha.com (empty to skip; existing alerts stay)'
}
if ($env:NASHA_ALERT_EMAIL -and (Test-NoMailbox $env:NASHA_ALERT_EMAIL)) {
  Remove-Item Env:NASHA_ALERT_EMAIL
  Fail 'The alert email cannot be on svnasha.com or sailingnasha.com: there is no mailbox there. Use a real mailbox. Nothing was deployed.'
}

# Optional values that earlier deploys may have set. When one is empty the
# deploy writes an empty value, so read the what-if for these.
$optional = 'NASHA_DMARC_RUA', 'NASHA_BOAT_TENANT_ID', 'NASHA_BOAT_API_CLIENT_ID', 'NASHA_BOAT_DEVICE_CLIENT_IDS', 'NASHA_MCP_TENANT_ID', 'NASHA_MCP_AUDIENCE', 'NASHA_MCP_PUBLIC_BASE_URL', 'NASHA_MCP_INSTANCE', 'NASHA_MCP_AUTHORIZATION_INSTANCE', 'NASHA_MCP_ALLOWED_CLIENTS', 'NASHA_ENTRA_DOMAIN_TXT'
foreach ($name in $optional) {
  if (-not [Environment]::GetEnvironmentVariable($name)) {
    Write-Host "Not set: $name (empty is written if the template reads it)" -ForegroundColor Yellow
  }
}

$common = @(
  '--subscription', 'sub-free', '--location', 'eastus2', '--name', 'svnasha-site',
  '--template-file', 'Infra/main.bicep', '--parameters', 'Infra/main.prod.bicepparam'
)

Write-Host "`n=== what-if (nothing changes) ===" -ForegroundColor Cyan
$whatIf = Join-Path $tmp 'whatif.txt'
az deployment sub what-if @common 2>&1 | Tee-Object -FilePath $whatIf
if ($LASTEXITCODE -ne 0) { Fail "what-if failed. Output saved in $whatIf" }
Write-Host "`nSaved in $whatIf. Read it: new items start with '+' (the '~' lines are usual what-if noise, see docs/guides/deploy.md)." -ForegroundColor Cyan

if (-not $Create) {
  Write-Host 'To deploy after reading it: scripts/deploy-infra.ps1 -Create'
  exit 0
}

$answer = Read-Host "`nType yes to deploy to production"
if ($answer -ne 'yes') { Fail 'Not deployed.' }

Write-Host "`n=== create ===" -ForegroundColor Cyan
az deployment sub create @common
if ($LASTEXITCODE -ne 0) { Fail 'The deployment failed. Read the error above.' }
Write-Host "`nDone. Check the new items in the Azure portal or with the command that needs them." -ForegroundColor Green
