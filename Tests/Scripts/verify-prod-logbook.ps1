# Read-only check of the production logbook: NashaApp logbook verify --env prod.
# Usage (from any folder):   Tests/Scripts/verify-prod-logbook.ps1
# It never writes. Uses your own Azure sign-in (--env prod) and asks you to type prod once.
# Read the answer: every check must pass; paste the report to Claude.
[CmdletBinding()]
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest


function Step([string]$text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Ask([string]$text) {
    Write-Host ""
    Write-Host ("`a>>> {0}" -f $text) -ForegroundColor Black -BackgroundColor Yellow
}
function Invoke-NashaApp([string[]]$cliArgs) {
    Ask 'NashaApp is starting. Do not type yet: after a few seconds it asks  Type ''prod'' to continue:  and then you type prod.'
    & dotnet run --project (Join-Path $RepoRoot 'Apps/NashaApp') -- @cliArgs
    if ($LASTEXITCODE -ne 0) { throw "NashaApp $($cliArgs -join ' ') failed (exit $LASTEXITCODE)" }
}

try {
    Step 'Production endpoints (not secrets; the CLI needs them in the environment)'
    if (-not $env:Nasha__Storage__CosmosEndpoint) { $env:Nasha__Storage__CosmosEndpoint = 'https://svnasha-cosmos.documents.azure.com:443/' }
    if (-not $env:Nasha__Storage__BlobEndpoint) { $env:Nasha__Storage__BlobEndpoint = 'https://svnashastorage.blob.core.windows.net/' }
    if (-not $env:Nasha__SecretStore__VaultName) { $env:Nasha__SecretStore__VaultName = 'svnasha-kv' }
    if (-not $env:NASHA_OWNER_OBJECT_ID) { $env:NASHA_OWNER_OBJECT_ID = (az ad signed-in-user show --query id -o tsv).Trim() }
    if (-not $env:NASHA_OWNER_OBJECT_ID) { throw 'Could not read your Entra object id: run az login first.' }
    Write-Host '   set for this run only (your Entra object id comes from az, not printed)'

    Step 'Read-only check: logbook verify --env prod'
    Invoke-NashaApp @('logbook', 'verify', '--env', 'prod')

    Write-Host ""; Write-Host "Done, nothing was written. Tell Claude the result." -ForegroundColor Green
}
finally {
}
