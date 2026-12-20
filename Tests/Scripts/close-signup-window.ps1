# Close the Entra sign-up window on svnasha-signin (open item #5, docs/architecture/people/people.md section 4).
# Usage (from any folder):
#   Tests/Scripts/close-signup-window.ps1            # shows status and the people list, changes nothing
#   Tests/Scripts/close-signup-window.ps1 -Apply     # same, then asks you to type CLOSE, closes it, reads it back
# Needs the Entra login in ~/.azure-svnasha (users.md section 2.1). Prints names and emails of your own tenant: do not paste the output anywhere public.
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
    Write-Host ("`a>>> YOU MUST TYPE SOMETHING: {0}" -f $text) -ForegroundColor Black -BackgroundColor Yellow
}
function Invoke-Users([string[]]$usersArgs) {
    & dotnet run --project (Join-Path $RepoRoot 'Apps/NashaApp') -- users @usersArgs
    if ($LASTEXITCODE -ne 0) { throw "users $($usersArgs -join ' ') failed (exit $LASTEXITCODE)" }
}

Step '0. Tenant (read from your svnasha Azure profile, not printed)'
if (-not $env:NASHA_ENTRA_TENANT_ID) {
    $env:AZURE_CONFIG_DIR = Join-Path $HOME '.azure-svnasha'
    try { $env:NASHA_ENTRA_TENANT_ID = (az account show --query tenantId -o tsv).Trim() }
    finally { Remove-Item Env:AZURE_CONFIG_DIR -ErrorAction SilentlyContinue }
}
if (-not $env:NASHA_ENTRA_TENANT_ID) { throw 'No svnasha login found: run  $env:AZURE_CONFIG_DIR=$HOME/.azure-svnasha; az login --allow-no-subscriptions --tenant <svnasha tenant id>  first.' }
Write-Host '   set for this run only'

Step '1. Status: is sign-up ON, and how many people hold each role'
Invoke-Users @('status')

Step '2. Who is in the tenant (look for anyone you do not know)'
Invoke-Users @('list')

if (-not $Apply) {
    Write-Host ""; Write-Host 'Nothing changed. Run again with -Apply to close the window.' -ForegroundColor Yellow
    return
}

Step '3. Close the window'
Ask 'type  CLOSE  and press Enter'
$answer = Read-Host 'Type CLOSE to turn sign-up OFF on svnasha-signin'
if ($answer -ne 'CLOSE') { throw 'Not confirmed. Nothing was changed.' }
Invoke-Users @('close-window', '--apply')

Step '4. Read it back'
Invoke-Users @('status')
Write-Host ""; Write-Host 'Done. Sign-up should say OFF above.' -ForegroundColor Green
Remove-Item Env:NASHA_ENTRA_TENANT_ID -ErrorAction SilentlyContinue
