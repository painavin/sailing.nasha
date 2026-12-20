# Reprocess the production passage log after the stay deploy (open items #75 and #79, deploy.md section 4.3).
# Usage (from any folder):
#   Tests/Scripts/reprocess-prod-stays.ps1              # dry run only: shows what the reprocess would do
#   Tests/Scripts/reprocess-prod-stays.ps1 -Apply       # dry run, then asks you to type REPROCESS, then reprocesses and recounts
# Run it only AFTER CI has published the API (the repo here must be at the same commit as origin/main).
# Uses your own Azure sign-in (--env prod). Prints counts only, never a position.
[CmdletBinding()]
param(
    [switch]$Apply,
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
    Step 'Check the repo is at origin/main'
    git -C $RepoRoot fetch origin --quiet
    $head = (git -C $RepoRoot rev-parse HEAD).Trim()
    $origin = (git -C $RepoRoot rev-parse origin/main).Trim()
    if ($head -ne $origin) { throw "HEAD ($head) is not origin/main ($origin). Pull or push first." }
    Write-Host "   at $($head.Substring(0, 7))"

    Step 'Production endpoints (not secrets; the CLI needs them in the environment)'
    if (-not $env:Nasha__Storage__CosmosEndpoint) { $env:Nasha__Storage__CosmosEndpoint = 'https://svnasha-cosmos.documents.azure.com:443/' }
    if (-not $env:Nasha__Storage__BlobEndpoint) { $env:Nasha__Storage__BlobEndpoint = 'https://svnashastorage.blob.core.windows.net/' }
    if (-not $env:Nasha__SecretStore__VaultName) { $env:Nasha__SecretStore__VaultName = 'svnasha-kv' }
    if (-not $env:NASHA_OWNER_OBJECT_ID) { $env:NASHA_OWNER_OBJECT_ID = (az ad signed-in-user show --query id -o tsv).Trim() }
    if (-not $env:NASHA_OWNER_OBJECT_ID) { throw 'Could not read your Entra object id: run az login first.' }
    Write-Host '   set for this run only (your Entra object id comes from az, not printed)'

    Step '1. Dry run: tracking process --reprocess --env prod (nothing is written)'
    Write-Host '   Read the "Hidden passages" and "Stays" lines. If some hidden passages have no match they become visible when you apply.'
    Invoke-NashaApp @('tracking', 'process', '--reprocess', '--env', 'prod')

    if (-not $Apply) {
        Write-Host ""; Write-Host 'Dry run only. Run again with -Apply to reprocess.' -ForegroundColor Yellow
        return
    }

    Step '2. Apply'
    Ask 'type  REPROCESS  and press Enter'
    $answer = Read-Host 'Type REPROCESS to reprocess the production passage log and recount the stats'
    if ($answer -ne 'REPROCESS') { throw 'Not confirmed. Nothing was written.' }

    $applyArgs = @('tracking', 'process', '--apply', '--reprocess', '--env', 'prod')
    Invoke-NashaApp $applyArgs

    Step '3. Recount the lifetime stats'
    Invoke-NashaApp @('tracking', 'stats', '--apply', '--env', 'prod')

    Step '4. Check the public answers (counts only)'
    $passages = Invoke-RestMethod 'https://www.sailingnasha.com/api/public/passages'
    $passageCount = @($passages.features).Count
    $stayCount = @($passages.stays).Count
    Write-Host "   public passages: $passageCount, public stays: $stayCount"
    $stats = Invoke-RestMethod 'https://www.sailingnasha.com/api/stats/lifetime'
    Write-Host ("   nights: anchor {0}, mooring {1}, marina {2}" -f $stats.nightsAtAnchor, $stats.nightsOnMooring, $stats.nightsInMarina)
    Write-Host ""; Write-Host "Done." -ForegroundColor Green
}
finally {
    Remove-Item Env:Nasha__Storage__CosmosEndpoint, Env:Nasha__Storage__BlobEndpoint, Env:Nasha__SecretStore__VaultName, Env:NASHA_OWNER_OBJECT_ID -ErrorAction SilentlyContinue
}
