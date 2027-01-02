# Runs NashaApp against the LOCAL SQLite database (the one run-local.ps1 serves),
# for this one run only. It never touches Azure: the Cosmos and blob endpoints
# are unset and the environment is Local.
# Usage, from the project root (it adds --env local itself):
#   scripts/nasha-local.ps1 import <file>            # dry run: changes nothing
#   scripts/nasha-local.ps1 import <file> --apply
#   scripts/nasha-local.ps1 export
#   scripts/nasha-local.ps1 verify <file>
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

if ($env:Nasha__Environment -in @('Test', 'Prod')) {
    throw "Nasha__Environment is $($env:Nasha__Environment): refusing to run against Local."
}

$values = [ordered]@{
    Nasha__Environment             = 'Local'
    Nasha__Storage__Provider       = 'Sqlite'
    Nasha__Storage__CosmosEndpoint = $null
    Nasha__Storage__BlobEndpoint   = $null
    Nasha__Storage__SqlitePath     = $null
}
$saved = @{}
foreach ($name in $values.Keys) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    foreach ($name in $values.Keys) {
        [Environment]::SetEnvironmentVariable($name, $(if ($values[$name]) { $values[$name] } else { [NullString]::Value }))
    }
    & dotnet run --project (Join-Path $repo 'Apps/NashaApp') -- @args --env local
    if ($LASTEXITCODE -ne 0) { throw "NashaApp failed (exit $LASTEXITCODE)" }
}
finally {
    foreach ($name in $values.Keys) {
        [Environment]::SetEnvironmentVariable($name, $(if ($saved[$name]) { $saved[$name] } else { [NullString]::Value }))
    }
}
