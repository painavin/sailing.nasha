# Gives svnasha-web the connector's one scope, mcp.access, and retires the
# two first-trial scopes (mcp.read, mcp.write). Run the consent cleanup first.
#   Tests/Scripts/set-connector-scope.ps1           preview
#   Tests/Scripts/set-connector-scope.ps1 -Apply    after "yes"
# Needs the svnasha admin sign-in (~/.azure-svnasha). Only the scopes change.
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

$serverAppId = 'ff6af954-3f5e-4a87-939c-fe91801f7de0'
$newName = 'mcp.access'
$oldNames = @('mcp.read', 'mcp.write')

$server = (Call GET "$graph/applications?`$filter=appId eq '$serverAppId'" $null).value[0]
if ($null -eq $server) { Fail 'svnasha-web not found.' }
$scopes = @($server.api.oauth2PermissionScopes)
$hasNew = $null -ne ($scopes | Where-Object { $_.value -eq $newName })
$old = @($scopes | Where-Object { $oldNames -contains $_.value })
$pre = @($server.api.preAuthorizedApplications)

Write-Host "`
svnasha-web scopes now: $(($scopes | ForEach-Object { $_.value }) -join ', ')" -ForegroundColor Cyan
Write-Host "Will add ${newName}: $(if ($hasNew) { 'already there' } else { 'yes' })"
Write-Host "Will remove: $(if ($old) { ($old | ForEach-Object { $_.value }) -join ', ' } else { 'nothing' })"
if ($pre.Count -gt 0) {
  Write-Host "Pre-authorized clients still listed: $($pre.Count). Run Tests/Scripts/remove-assistant-consent-setup.ps1 -Apply first." -ForegroundColor Red
  if ($Apply) { exit 1 }
}
if (-not $Apply) { Write-Host "`
Nothing changed. To apply: add -Apply"; exit 0 }
if ($hasNew -and -not $old) { Write-Host 'Nothing to do.'; exit 0 }

$answer = Read-Host "`
Type yes to change the scopes"
if ($answer -ne 'yes') { Fail 'Nothing changed.' }

# Entra needs three steps: add the new one, disable the old, then delete them.
if (-not $hasNew) {
  $added = @($scopes | ForEach-Object { $_ }) + @{
    id = [guid]::NewGuid().ToString()
    value = $newName
    type = 'User'
    isEnabled = $true
    adminConsentDisplayName = 'Use the connector'
    adminConsentDescription = 'Use the connector; your site roles decide what you may do'
    userConsentDisplayName = 'Use the connector'
    userConsentDescription = 'Use the connector; your site roles decide what you may do'
  }
  Call PATCH "$graph/applications/$($server.id)" @{ api = @{ oauth2PermissionScopes = $added } } | Out-Null
  Write-Host "added $newName"
}
if ($old) {
  $current = @((Call GET "$graph/applications/$($server.id)" $null).api.oauth2PermissionScopes)
  $disabled = @($current | ForEach-Object {
    if ($oldNames -contains $_.value) { $_.isEnabled = $false }
    $_
  })
  Call PATCH "$graph/applications/$($server.id)" @{ api = @{ oauth2PermissionScopes = $disabled } } | Out-Null
  $fresh = (Call GET "$graph/applications/$($server.id)" $null).api.oauth2PermissionScopes
  $kept = @($fresh | Where-Object { $oldNames -notcontains $_.value })
  Call PATCH "$graph/applications/$($server.id)" @{ api = @{ oauth2PermissionScopes = $kept } } | Out-Null
  Write-Host "removed $($oldNames -join ', ')"
}
Write-Host "`
Done." -ForegroundColor Green
