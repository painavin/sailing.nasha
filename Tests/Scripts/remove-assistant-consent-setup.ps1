# Removes what the client-ID-metadata (CIMD) trial put into the svnasha
# tenant: the "Claude" agent identity with its consent grants, and the stale
# pre-authorized entries of the two deleted connector clients.
#   Tests/Scripts/remove-assistant-consent-setup.ps1          preview
#   Tests/Scripts/remove-assistant-consent-setup.ps1 -Apply   after "yes"
# Needs the svnasha admin sign-in (~/.azure-svnasha). Nothing else changes.
param([switch]$Apply)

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

$clientUrl = 'https://claude.ai/oauth/mcp-oauth-client-metadata'
$serverAppId = 'ff6af954-3f5e-4a87-939c-fe91801f7de0'
$staleClients = @(
  '148d56d6-77ef-48f7-85a2-dd7702863784',
  'd004a05c-5509-4e29-8aa3-217cd29d5b6f'
)

$agent = @((Call GET "$beta/servicePrincipals/microsoft.graph.agentIdentity?`$filter=clientIdMetadataDocumentUrl eq '$clientUrl'&`$count=true" $null).value)[0]
$grants = @()
if ($agent) {
  $grants = @((Call GET "$graph/oauth2PermissionGrants?`$filter=clientId eq '$($agent.id)'" $null).value)
}
$server = (Call GET "$graph/applications?`$filter=appId eq '$serverAppId'&`$select=id,api" $null).value[0]
$stale = @($server.api.preAuthorizedApplications | Where-Object { $staleClients -contains $_.appId })
$keep = @($server.api.preAuthorizedApplications | Where-Object { $staleClients -notcontains $_.appId })

Write-Host "`n=== To remove ===" -ForegroundColor Cyan
if ($agent) { Write-Host "agent identity '$($agent.displayName)'  $($agent.id)" } else { Write-Host 'agent identity: none' }
foreach ($one in $grants) { Write-Host "  grant $($one.id)  scope '$($one.scope.Trim())'" }
foreach ($one in $stale) { Write-Host "pre-authorized entry for deleted client $($one.appId)" }
Write-Host "pre-authorized entries kept: $($keep.Count)"

if (-not $agent -and -not $stale) { Write-Host 'Nothing to remove.'; exit 0 }
if (-not $Apply) { Write-Host "`nNothing changed. To apply: add -Apply"; exit 0 }

$answer = Read-Host "`nType yes to remove these"
if ($answer -ne 'yes') { Fail 'Nothing changed.' }

foreach ($one in $grants) {
  Call DELETE "$graph/oauth2PermissionGrants/$($one.id)" $null | Out-Null
  Write-Host "removed grant $($one.id)"
}
if ($agent) {
  Call DELETE "$beta/servicePrincipals/$($agent.id)" $null | Out-Null
  Write-Host 'removed agent identity'
}
if ($stale) {
  Call PATCH "$graph/applications/$($server.id)" @{
    api = @{ preAuthorizedApplications = $keep }
  } | Out-Null
  Write-Host 'removed stale pre-authorized entries'
}
Write-Host "`nDone." -ForegroundColor Green
