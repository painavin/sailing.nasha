# Runs NashaApp against production with the public endpoints and your own
# Azure sign-in set for this one run (deploy.md, "Setup for any production run").
# Usage, from the project root (it adds --env prod itself):
#   scripts/nasha-prod.ps1 export             # one .sqlite file in .nasha-data/exports/
#   scripts/nasha-prod.ps1 verify <file>      # counts and integrity check
#   scripts/nasha-prod.ps1 import <file>      # dry run: changes nothing
#   scripts/nasha-prod.ps1 import <file> --apply
# NashaApp asks you to type prod; a write also checks you are the Owner.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

$names = @(
    'Nasha__Storage__CosmosEndpoint', 'Nasha__Storage__BlobEndpoint',
    'Nasha__SecretStore__VaultName', 'NASHA_OWNER_OBJECT_ID',
    'AZURE_CONFIG_DIR'
)
$saved = @{}
foreach ($name in $names) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    # The Azure resources trust the subscription's tenant: use the default
    # az profile, not the svnasha-tenant one (Tests/Scripts/entra.ps1 sign-in).
    $env:AZURE_CONFIG_DIR = $null
    $env:Nasha__Storage__CosmosEndpoint = 'https://svnasha-cosmos.documents.azure.com:443/'
    $env:Nasha__Storage__BlobEndpoint = 'https://svnashastorage.blob.core.windows.net/'
    $env:Nasha__SecretStore__VaultName = 'svnasha-kv'
    $env:NASHA_OWNER_OBJECT_ID = (az ad signed-in-user show --query id -o tsv).Trim()
    if (-not $env:NASHA_OWNER_OBJECT_ID) { throw 'Not signed in: run az login first.' }

    Write-Host "After a few seconds NashaApp asks: Type 'prod' to continue. Then type prod." -ForegroundColor Yellow
    & dotnet run --project (Join-Path $repo 'Apps/NashaApp') -- @args --env prod
    if ($LASTEXITCODE -ne 0) { throw "NashaApp failed (exit $LASTEXITCODE)" }
}
finally {
    foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}
