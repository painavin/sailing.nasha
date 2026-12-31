# Removes the "svnasha-microsoft-signin" app registration from the navinpai
# (workforce) tenant, leaving the one in the svnasha tenant.
#   Tests/Scripts/remove-navinpai-signin-app.ps1          preview
#   Tests/Scripts/remove-navinpai-signin-app.ps1 -Apply   after "yes"
# Needs your normal Azure sign-in to navinpai.onmicrosoft.com
# (az login --allow-no-subscriptions --tenant navinpai.onmicrosoft.com).
# Entra keeps a deleted app for 30 days (Deleted applications) so it can be
# restored. Nothing else changes.
# Reference: docs/architecture/people/people.md (the Microsoft sign-in app).
param(
    [switch]$Apply,
    [string]$ExpectedDomain = 'navinpai.onmicrosoft.com',
    [string]$AppName = 'svnasha-microsoft-signin'
)

$ErrorActionPreference = 'Stop'

function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

$graph = 'https://graph.microsoft.com/v1.0'

$org = az rest --method GET --url "$graph/organization" -o json 2>$null
if ($LASTEXITCODE -ne 0) {
    Fail "Not signed in: az login --allow-no-subscriptions --tenant $ExpectedDomain"
}
$tenant = @(($org | ConvertFrom-Json).value)[0]
$domains = @($tenant.verifiedDomains | ForEach-Object { $_.name })
if ($domains -notcontains $ExpectedDomain) {
    Fail "Signed in to tenant $($tenant.id) ($($domains -join ', ')), not $ExpectedDomain."
}

$filter = [uri]::EscapeDataString("displayName eq '$AppName'")
$found = az rest --method GET -o json `
    --url "$graph/applications?`$filter=$filter&`$select=id,appId,displayName,createdDateTime"
if ($LASTEXITCODE -ne 0) { Fail 'Could not list the app registrations.' }
$apps = @(($found | ConvertFrom-Json).value)

Write-Host "`nTenant : $ExpectedDomain ($($tenant.id))" -ForegroundColor Cyan
Write-Host "=== To remove ===" -ForegroundColor Cyan
if ($apps.Count -eq 0) { Write-Host "No app named $AppName."; exit 0 }
foreach ($app in $apps) {
    Write-Host "$($app.displayName)  client id $($app.appId)  object id $($app.id)  created $($app.createdDateTime)"
}

if (-not $Apply) { Write-Host "`nNothing changed. To apply: add -Apply"; exit 0 }

$answer = Read-Host "`nType yes to remove these from $ExpectedDomain"
if ($answer -ne 'yes') { Fail 'Nothing changed.' }

foreach ($app in $apps) {
    az rest --method DELETE --url "$graph/applications/$($app.id)" | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail "Could not remove $($app.id)." }
    Write-Host "removed $($app.displayName) $($app.appId)"
}
Write-Host "`nDone. Restorable for 30 days under Deleted applications." -ForegroundColor Green
