# Reimport the GPS fixes after the GPS fix rename (a clean break, no migration).
# Usage (from any folder):
#   Tests/Scripts/reimport-gps-fixes.ps1 -Target Local              # shows the plan only
#   Tests/Scripts/reimport-gps-fixes.ps1 -Target Local -Apply
#   Tests/Scripts/reimport-gps-fixes.ps1 -Target Azure              # read-only checks and the plan
#   Tests/Scripts/reimport-gps-fixes.ps1 -Target Azure -Apply
# Azure: run it only AFTER the rename is pushed and CI has deployed the API (the old code writes the old names).
# Every destructive step asks you to type its name first. Nothing prints a position: only counts.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Local', 'Azure')][string]$Target,
    # The full MapShare history kept outside the repo; only 2025 onwards is imported (--since).
    [string]$GarminFile = (Join-Path $PSScriptRoot '../../.nasha-data/inreach/inreach-navinpai-all.kml'),
    [ValidateNotNullOrEmpty()][string]$Since = '2025-01-01T00:00:00Z',   # 2025 onwards only (Navin, 2026-12-11)
    [switch]$Apply,
    [switch]$SkipDelete,   # Azure: you already deleted the telemetry container
    [switch]$Publish,      # Azure: also run the public passages and stats steps (see the open items list first)
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'

function Step([string]$text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Note([string]$text) { Write-Host "   $text" }
function Run([string]$what, [scriptblock]$block) {
    Note "> $what"
    & $block
    if ($LASTEXITCODE -ne 0) { throw "Failed ($LASTEXITCODE): $what" }
}
function Confirm-Typed([string]$phrase) {
    $answer = Read-Host "   Type '$phrase' to continue (anything else stops)"
    if ($answer -ne $phrase) { throw "Stopped: you did not type '$phrase'." }
}
# Not named Cli: that is a built-in PowerShell alias (Clear-Item) and wins over a function.
function Invoke-NashaApp([string[]]$cliArgs) {
    dotnet run --project (Join-Path $RepoRoot 'Apps/NashaApp') -- @cliArgs 2>&1 | ForEach-Object { $script:captured += "$_"; $_ }
}
function Assert-FixesRead {
    # A run that read no GPS fixes means the import went to a different store than the process step reads.
    $line = $script:captured | Where-Object { $_ -match 'GPS fixes read: (\d+)' } | Select-Object -Last 1
    if (-not $line -or $line -match 'GPS fixes read: 0\b') { throw "tracking process read 0 GPS fixes: the import and the process step are not using the same store. Nothing else was changed." }
}
$script:captured = @()

try {
    $GarminFile = (Resolve-Path -LiteralPath $GarminFile).Path
    $sinceArgs = @('--since', $Since)
    Step "Plan ($Target, $(if ($Apply) { 'APPLY' } else { 'dry run: nothing is changed' }))"
    Note "Garmin file: $GarminFile"
    Note "Since: $Since (2025 onwards only)"

    if ($Target -eq 'Local') {
        $db = Join-Path $RepoRoot '.nasha-data/localdb/nasha.db'
        Note "1. Move $db aside (a dated backup, not deleted)."
        Note "2. tracking import-garmin --apply --env local"
        Note "3. tracking process --apply --reprocess --env local"

        if (-not $Apply) { Write-Host ""; Write-Host "Dry run only. Add -Apply to do it." -ForegroundColor Yellow; return }
        if (Get-Process -Name 'NashaWeb' -ErrorAction SilentlyContinue) { throw "NashaWeb is running: stop it first." }

        # Local defaults to the in-memory store, which a separate process cannot see; Sqlite shares .nasha-data/localdb/nasha.db.
        $env:Nasha__Storage__Provider = 'Sqlite'

        Step "1. Move the old local database aside"
        foreach ($suffix in '', '-shm', '-wal') {
            $file = "$db$suffix"
            if (Test-Path -LiteralPath $file) {
                Move-Item -LiteralPath $file -Destination "$file.before-gps-fix-rename-$stamp"
                Note "moved $(Split-Path $file -Leaf)"
            }
        }

        Step "2. Import the Garmin file into the new local store"
        Run 'tracking import-garmin --apply --env local' { Invoke-NashaApp (@('tracking', 'import-garmin', '--file', $GarminFile) + $sinceArgs + @('--apply', '--env', 'local')) }

        Step "3. Cut the GPS fixes into Legs and Stays"
        $script:captured = @()
        Run 'tracking process --apply --reprocess --env local' { Invoke-NashaApp @('tracking', 'process', '--apply', '--reprocess', '--env', 'local') }
        Assert-FixesRead

        Write-Host ""; Write-Host "Local reimport done. The old database is kept next to it as *.before-gps-fix-rename-$stamp (delete it when happy)." -ForegroundColor Green
        return
    }

    # ---- Azure ----
    $subscription = 'sub-free'; $rg = 'svnasha-rg'; $account = 'svnasha-cosmos'; $db = 'nasha'; $container = 'telemetry'
    Note "1. Preflight (read-only): pushed? CI green? signed in? container there?"
    Note "2. Delete the '$container' container (it holds only GPS fixes)."
    Note "3. Recreate it from the Bicep module: what-if shown, then deploy only the Cosmos module."
    Note "4. tracking import-garmin --apply --env prod   (you type 'prod' when asked)"
    Note "5. tracking process --apply --reprocess --env prod"
    if ($Publish) { Note "6. tracking public --apply --env prod, then tracking stats --apply --env prod" }

    # A Local run in the same shell leaves Sqlite set, and production refuses it: clear it for Azure.
    Remove-Item Env:Nasha__Storage__Provider -ErrorAction SilentlyContinue

    Step "Preflight (read-only)"
    Run 'az account show' { az account show --query "{name:name, user:user.name}" -o table }
    Run 'git fetch' { git -C $RepoRoot fetch --quiet origin }
    $head = (git -C $RepoRoot rev-parse HEAD).Trim()
    $remote = (git -C $RepoRoot rev-parse origin/main).Trim()
    if ($head -ne $remote) { throw "Local HEAD is not origin/main: push the rename first (the old code writes the old names)." }
    Note "HEAD equals origin/main ($($head.Substring(0, 7)))."
    $ci = gh run list --branch main --limit 5 --json headSha,conclusion,status,name --jq ".[] | select(.headSha==`"$head`") | `"\(.name) \(.status) \(.conclusion)`""
    Note "CI runs for this commit:"; $ci | ForEach-Object { Note "  $_" }
    if (-not ($ci | Where-Object { $_ -match 'completed success' })) { throw "CI has not completed successfully for this commit yet: wait for it (the deploy is part of it)." }
    Run "az cosmosdb sql container show $container" { az cosmosdb sql container show --account-name $account --database-name $db --name $container --resource-group $rg --subscription $subscription --query "{name:name, keyPaths:resource.partitionKey.paths, kind:resource.partitionKey.kind}" -o table }

    if (-not $Apply) { Write-Host ""; Write-Host "Dry run only. Add -Apply to do steps 2 to 5." -ForegroundColor Yellow; return }

    if (-not $env:NASHA_OWNER_OBJECT_ID) { $env:NASHA_OWNER_OBJECT_ID = (az ad signed-in-user show --query id -o tsv).Trim() }

    if (-not $SkipDelete) {
        Step "2. Delete the '$container' container in $account (all stored GPS fixes in Azure go)"
        Confirm-Typed "delete $container"
        Run "az cosmosdb sql container delete $container" { az cosmosdb sql container delete --account-name $account --database-name $db --name $container --resource-group $rg --subscription $subscription --yes }
    } else { Note "Skipping the delete (-SkipDelete)." }

    Step "3. Recreate it from Infra/modules/cosmos.bicep (what-if first)"
    $params = Join-Path ([IO.Path]::GetTempPath()) "cosmos-params-$stamp.json"
    @{
        '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
        contentVersion = '1.0.0.0'
        parameters = @{
            name = @{ value = $account }
            location = @{ value = 'eastus2' }
            tags = @{ value = @{ env = 'prod'; project = 'svnasha' } }
            isProd = @{ value = $true }
            functionAppName = @{ value = 'svnasha-fn' }
            ownerPrincipalId = @{ value = $env:NASHA_OWNER_OBJECT_ID }
        }
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $params
    $template = Join-Path $RepoRoot 'Infra/modules/cosmos.bicep'
    Run 'az deployment group what-if (Cosmos module)' { az deployment group what-if --subscription $subscription --resource-group $rg --template-file $template --parameters "@$params" --no-pretty-print --result-format ResourceIdOnly }
    Note "Read the what-if above: it should show only the telemetry container being created (and nothing deleted)."
    Confirm-Typed 'deploy cosmos'
    Run 'az deployment group create (Cosmos module)' { az deployment group create --subscription $subscription --resource-group $rg --name "cosmos-recreate-$stamp" --template-file $template --parameters "@$params" --query "properties.provisioningState" -o tsv }
    Remove-Item -LiteralPath $params -ErrorAction SilentlyContinue
    Run "az cosmosdb sql container show $container" { az cosmosdb sql container show --account-name $account --database-name $db --name $container --resource-group $rg --subscription $subscription --query "{name:name, keyPaths:resource.partitionKey.paths, kind:resource.partitionKey.kind}" -o table }

    Step "4. Import the Garmin file into Azure (you will be asked to type 'prod')"
    Run 'tracking import-garmin --apply --env prod' { Invoke-NashaApp (@('tracking', 'import-garmin', '--file', $GarminFile) + $sinceArgs + @('--apply', '--env', 'prod')) }

    Step "5. Cut the GPS fixes into Legs and Stays (reprocess the stored segments)"
    $script:captured = @()
    Run 'tracking process --apply --reprocess --env prod' { Invoke-NashaApp @('tracking', 'process', '--apply', '--reprocess', '--env', 'prod') }
    Assert-FixesRead

    if ($Publish) {
        Step "6. Reprocess the public passages and the stats"
        Run 'tracking public --apply --env prod' { Invoke-NashaApp @('tracking', 'public', '--apply', '--env', 'prod') }
        Run 'tracking stats --apply --env prod' { Invoke-NashaApp @('tracking', 'stats', '--apply', '--env', 'prod') }
    } else {
        Write-Host ""; Write-Host "Not run: the public passages and the stats. Press 'Process positions' on the settings page, or rerun the verbs with -Publish, once you are happy with the segments." -ForegroundColor Yellow
    }
    Write-Host ""; Write-Host "Azure reimport done." -ForegroundColor Green
}
finally {
    if ($Target -eq 'Local') { Remove-Item Env:Nasha__Storage__Provider -ErrorAction SilentlyContinue }
}
