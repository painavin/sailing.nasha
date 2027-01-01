# Creates the one connector client in the svnasha tenant for Claude.ai:
# a public client (no secret) pre-authorized for the connector's scopes, so
# its sign-in shows no consent screen. People paste only its client id.
#   Tests/Scripts/create-connector-client.ps1              preview
#   Tests/Scripts/create-connector-client.ps1 -Apply       after "yes"
#   the connector's one scope, mcp.access, is pre-authorized
# Needs the svnasha admin sign-in (~/.azure-svnasha). Safe to run again.
param(
  [string[]]$Scopes = @('mcp.access'),
  [switch]$Apply
)

$ErrorActionPreference = 'Stop'

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

$svnashaTenant = 'e467d860-84b4-4c5f-8319-1ca3e6f20db2'
$graph = 'https://graph.microsoft.com/v1.0'
$beta = 'https://graph.microsoft.com/beta'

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
    $out = az rest --method $method --url $url --headers 'ConsistencyLevel=eventual' -o json
  }
  if ($LASTEXITCODE -ne 0) { Fail "FAILED: $method $url" }
  if ($out) { return ($out | ConvertFrom-Json) }
}

$serverAppId = 'ff6af954-3f5e-4a87-939c-fe91801f7de0'
$clientName = 'svnasha-mcp-client'
$redirects = @(
  'https://claude.ai/api/mcp/auth_callback',
  'https://claude.com/api/mcp/auth_callback',
  'http://localhost/callback'
)

$server = (Call GET "$graph/applications?`$filter=appId eq '$serverAppId'" $null).value[0]
if ($null -eq $server) { Fail 'svnasha-web not found.' }
$scopeIds = @()
foreach ($name in $Scopes) {
  $found = $server.api.oauth2PermissionScopes | Where-Object { $_.value -eq $name }
  if ($null -eq $found) { Fail "svnasha-web has no scope '$name'." }
  $scopeIds += $found.id
}
$app = @((Call GET "$graph/applications?`$filter=displayName eq '$clientName'" $null).value)[0]

Write-Host "`nClient  : $clientName  ($(if ($app) { 'exists, client id ' + $app.appId } else { 'will be created' }))" -ForegroundColor Cyan
Write-Host 'Type    : public client, no secret'
Write-Host "Redirect: $($redirects -join ', ')"
Write-Host "Scopes  : $($Scopes -join ' ') pre-authorized on svnasha-web"
if (-not $Apply) { Write-Host "`nNothing changed. To apply: add -Apply"; exit 0 }

$answer = Read-Host "`nType yes to create or update it"
if ($answer -ne 'yes') { Fail 'Nothing changed.' }

if ($null -eq $app) {
  $app = Call POST "$graph/applications" @{
    displayName = $clientName
    signInAudience = 'AzureADMyOrg'
    isFallbackPublicClient = $true
    publicClient = @{ redirectUris = $redirects }
  }
  Write-Host "created app $($app.appId)"
} else {
  Call PATCH "$graph/applications/$($app.id)" @{
    isFallbackPublicClient = $true
    publicClient = @{ redirectUris = $redirects }
  } | Out-Null
  Write-Host 'updated app'
}

$sp = @((Call GET "$graph/servicePrincipals?`$filter=appId eq '$($app.appId)'" $null).value)[0]
if ($null -eq $sp) {
  Call POST "$graph/servicePrincipals" @{ appId = $app.appId } | Out-Null
  Write-Host 'created enterprise app'
}

# A second request: Entra refuses to pre-authorize in the scopes' own PATCH.
$others = @($server.api.preAuthorizedApplications | Where-Object { $_.appId -ne $app.appId })
$entry = @{ appId = $app.appId; delegatedPermissionIds = $scopeIds }
Call PATCH "$graph/applications/$($server.id)" @{
  api = @{ preAuthorizedApplications = @($others + $entry) }
} | Out-Null
Write-Host 'pre-authorized on svnasha-web'

Write-Host "`nClient id: $($app.appId)" -ForegroundColor Green
Write-Host 'Claude.ai: add the connector https://www.svnasha.com/api/mcp, paste this client id, leave the secret empty.'
