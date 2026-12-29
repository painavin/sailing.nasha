# Removes the connector's trial leftovers in the svnasha tenant: the secrets
# of the two own client apps (all of them, including the older pair), and
# with -RemoveClients the two apps themselves (with their enterprise apps).
#   Tests/Scripts/remove-connector-leftovers.ps1                  preview
#   Tests/Scripts/remove-connector-leftovers.ps1 -Apply           secrets only
#   Tests/Scripts/remove-connector-leftovers.ps1 -Apply -RemoveClients
# Needs the svnasha admin sign-in (~/.azure-svnasha). It lists every other
# app in the tenant for you to look at and never touches those.
param(
  [switch]$Apply,
  [switch]$RemoveClients
)

$ErrorActionPreference = 'Stop'

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

$svnashaTenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2'
$clientAppIds = @(
  '148d56d6-77ef-48f7-85a2-dd7702863784', # svnasha-mcp-client-read
  'd004a05c-5509-4e29-8aa3-217cd29d5b6f'  # svnasha-mcp-client-readwrite
)
$graph = 'https://graph.microsoft.com/v1.0'

$configDir = Join-Path $HOME '.azure-svnasha'
if (-not (Test-Path $configDir)) { Fail "No ${configDir}: sign in to svnasha first." }
$env:AZURE_CONFIG_DIR = $configDir

$tenant = az account show --query tenantId -o tsv 2>$null
if ($LASTEXITCODE -ne 0) { Fail 'Not signed in to svnasha: az login --allow-no-subscriptions' }
if ($tenant -ne $svnashaTenant) { Fail "Signed in to $tenant, not $svnashaTenant." }

function Call($method, $url, $body) {
  if ($body) {
    $file = New-TemporaryFile
    try {
      $body | ConvertTo-Json -Compress -Depth 10 | Set-Content $file
      $out = az rest --method $method --url $url --headers 'Content-Type=application/json' --body "@$file" -o json
    } finally { Remove-Item $file -ErrorAction SilentlyContinue }
  } else {
    $out = az rest --method $method --url $url -o json
  }
  if ($LASTEXITCODE -ne 0) { Fail "FAILED: $method $url" }
  if ($out) { return ($out | ConvertFrom-Json) }
}

$targets = @()
foreach ($appId in $clientAppIds) {
  $found = (Call GET "$graph/applications?`$filter=appId eq '$appId'" $null).value
  if ($found) { $targets += $found[0] }
}

Write-Host "`n=== Client apps in svnasha ===" -ForegroundColor Cyan
if (-not $targets) { Write-Host 'none found (already removed)' }
foreach ($app in $targets) {
  Write-Host "$($app.displayName)  ($($app.appId))"
  foreach ($secret in $app.passwordCredentials) {
    Write-Host "   secret '$($secret.displayName)'  ends $($secret.endDateTime)  key $($secret.keyId)"
  }
  if (-not $app.passwordCredentials) { Write-Host '   no secrets' }
}

Write-Host "`n=== Other apps in svnasha (not touched) ===" -ForegroundColor Cyan
$all = (Call GET "$graph/applications?`$select=displayName,appId" $null).value
foreach ($app in $all) {
  if ($clientAppIds -notcontains $app.appId) {
    Write-Host "$($app.displayName)  ($($app.appId))"
  }
}

if ($RemoveClients) {
  Write-Host "`nWill delete the client apps above, with their secrets." -ForegroundColor Yellow
} else {
  Write-Host "`nWill remove every secret above. The apps stay (-RemoveClients deletes them)." -ForegroundColor Yellow
}
if (-not $Apply) { Write-Host 'Nothing changed. To apply: add -Apply'; exit 0 }
if (-not $targets) { exit 0 }

$answer = Read-Host "`nType yes to apply"
if ($answer -ne 'yes') { Fail 'Nothing changed.' }

foreach ($app in $targets) {
  if ($RemoveClients) {
    Call DELETE "$graph/applications/$($app.id)" $null | Out-Null
    Write-Host "deleted app $($app.displayName)"
    continue
  }
  foreach ($secret in $app.passwordCredentials) {
    Call POST "$graph/applications/$($app.id)/removePassword" @{ keyId = $secret.keyId } | Out-Null
    Write-Host "removed secret $($secret.keyId) of $($app.displayName)"
  }
}
Write-Host "`nDone. Deleted apps sit in the tenant's recycle bin for 30 days." -ForegroundColor Green
