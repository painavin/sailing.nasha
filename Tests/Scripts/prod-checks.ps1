<#
.SYNOPSIS
Checks and one reprocess against production data. Run from the project
root, signed in with az login (your own sign-in, --env prod).

.DESCRIPTION
Usage: Tests/Scripts/prod-checks.ps1 <action> [options]
With no action, or an unknown one, it prints the usage and exits with 1.
Counts only, never a position. The NashaApp actions ask you to type prod.

.PARAMETER Action
audit-counts       Read only: counts the entries in the audit blob container,
                   in total, per vessel and per action (-Account, -Container,
                   -Subscription, -Top). Reference: docs/architecture/common/
                   storage.md section 2.
future-gps-fixes   Read only: counts the stored GPS fixes dated more than
                   -Minutes ahead of their last write (-Account, -Database,
                   -Container, -Subscription, -Minutes, -ShowDays).
                   Reference: docs/architecture/tracking/position-data.md.
verify-logbook     Read only: NashaApp logbook verify --env prod.
reprocess-stays    Dry run of the passage log reprocess after the stay deploy
                   (docs/guides/deploy.md section 4.3); with -Apply it asks
                   you to type REPROCESS, then reprocesses and recounts.
                   Run only after CI has published the API.

.PARAMETER Account
audit-counts: storage account (default svnashastorage).
future-gps-fixes: Cosmos DB account (default svnasha-cosmos).

.PARAMETER Container
audit-counts: default audit. future-gps-fixes: default telemetry.

.PARAMETER Database
future-gps-fixes: default nasha.

.PARAMETER Subscription
audit-counts and future-gps-fixes: default sub-free.

.PARAMETER Top
audit-counts: how many actions to list (default 25).

.PARAMETER Minutes
future-gps-fixes: the lead that counts as ahead (default 15).

.PARAMETER ShowDays
future-gps-fixes: also print the count per day.

.PARAMETER Apply
reprocess-stays: really reprocess, after typing REPROCESS.

.PARAMETER RepoRoot
verify-logbook and reprocess-stays: the repository root.

.EXAMPLE
Tests/Scripts/prod-checks.ps1 audit-counts -Top 40
Tests/Scripts/prod-checks.ps1 future-gps-fixes -Minutes 15 -ShowDays
Tests/Scripts/prod-checks.ps1 verify-logbook
Tests/Scripts/prod-checks.ps1 reprocess-stays
Tests/Scripts/prod-checks.ps1 reprocess-stays -Apply
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Action,
    [string]$Account = '',
    [string]$Container = '',
    [string]$Database = 'nasha',
    [string]$Subscription = 'sub-free',
    [int]$Top = 25,
    [int]$Minutes = 15,
    [switch]$ShowDays,
    [switch]$Apply,
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
)

function Invoke-AuditCounts {
    if (-not $Account) { $Account = 'svnashastorage' }
    if (-not $Container) { $Container = 'audit' }
    $ErrorActionPreference = 'Stop'
    Set-StrictMode -Version Latest
    function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

    if (-not (Get-Command az -ErrorAction SilentlyContinue)) { Fail 'az not found on the path.' }
    az account show --query id -o tsv 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail 'Not signed in: az login' }

    $listed = az storage blob list --account-name $Account --container-name $Container `
        --subscription $Subscription --auth-mode login --query '[].{n:name,s:properties.contentLength}' -o json
    if ($LASTEXITCODE -ne 0) {
        Fail "Could not list $Account/$Container. You need the Storage Blob Data Reader role on the account."
    }
    $blobs = @($listed | ConvertFrom-Json)
    Write-Host "$($blobs.Count) blobs in $Account/$Container"

    $temp = Join-Path ([IO.Path]::GetTempPath()) ("nasha-audit-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    $byAction = @{}
    $byVessel = @{}
    $total = 0
    $first = $null
    $last = $null
    try {
        foreach ($blob in ($blobs | Sort-Object n)) {
            $file = Join-Path $temp 'one.jsonl'
            az storage blob download --account-name $Account --container-name $Container `
                --subscription $Subscription --auth-mode login --name $blob.n --file $file `
                --no-progress --overwrite true -o none
            if ($LASTEXITCODE -ne 0) { Fail "Could not read $($blob.n)." }
            $vessel = ($blob.n -split '/')[0]
            foreach ($line in (Get-Content -LiteralPath $file)) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                $entry = $line | ConvertFrom-Json
                $total++
                $action = if ($entry.PSObject.Properties['action']) { $entry.action } else { $entry.Action }
                $byAction[$action] = 1 + [int]$byAction[$action]
                $byVessel[$vessel] = 1 + [int]$byVessel[$vessel]
            }
            $day = ($blob.n -replace '^[^/]+/', '') -replace '\.jsonl$', ''
            if (-not $first -or $day -lt $first) { $first = $day }
            if (-not $last -or $day -gt $last) { $last = $day }
        }
    }
    finally {
        Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "`nTotal entries: $total (first blob day $first, last $last)" -ForegroundColor Cyan
    Write-Host "`nPer vessel prefix:"
    $byVessel.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object { '{0,8}  {1}' -f $_.Value, $_.Key }
    Write-Host "`nTop $Top actions:"
    $byAction.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First $Top |
        ForEach-Object { '{0,8}  {1}' -f $_.Value, $_.Key }
}

function Invoke-FutureGpsFixes {
    if (-not $Account) { $Account = 'svnasha-cosmos' }
    if (-not $Container) { $Container = 'telemetry' }
    $ErrorActionPreference = 'Stop'
    Set-StrictMode -Version Latest
    function Fail($message) { Write-Host $message -ForegroundColor Red; exit 1 }

    if (-not (Get-Command az -ErrorAction SilentlyContinue)) { Fail 'az not found on the path.' }
    az account show --query id -o tsv 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail 'Not signed in: az login' }

    $endpoint = "https://$Account.documents.azure.com"
    $token = az account get-access-token --resource $endpoint --subscription $Subscription `
        --query accessToken -o tsv
    if ($LASTEXITCODE -ne 0 -or -not $token) { Fail 'Could not get a Cosmos DB token.' }
    $auth = [uri]::EscapeDataString("type=aad&ver=1.0&sig=$token")

    $uri = "$endpoint/dbs/$Database/colls/$Container/docs"
    $body = @{
        query      = "SELECT c.vesselId, c.day, c.time, c._ts FROM c WHERE c.type = 'gpsFix'"
        parameters = @()
    } | ConvertTo-Json
    $headers = @{
        'Authorization'                                = $auth
        'x-ms-version'                                 = '2018-12-31'
        'x-ms-documentdb-isquery'                      = 'true'
        'x-ms-documentdb-query-enablecrosspartition'   = 'true'
        'x-ms-max-item-count'                          = '1000'
    }

    $total = 0
    $ahead = 0
    $latest = [TimeSpan]::Zero
    $byDay = @{}
    $continuation = $null
    do {
        if ($continuation) { $headers['x-ms-continuation'] = $continuation }
        else { $headers.Remove('x-ms-continuation') }
        try {
            $response = Invoke-WebRequest -Method Post -Uri $uri -Headers $headers -Body $body `
                -ContentType 'application/query+json' -UseBasicParsing
        }
        catch {
            Fail "Could not read $Account/$Database/$Container. You need a Cosmos DB data-plane read role. $($_.Exception.Message)"
        }
        $continuation = $response.Headers['x-ms-continuation']
        if ($continuation -is [array]) { $continuation = $continuation[0] }
        foreach ($item in ($response.Content | ConvertFrom-Json).Documents) {
            $total++
            $written = [DateTimeOffset]::FromUnixTimeSeconds([long]$item._ts)
            $recorded = [DateTimeOffset]::FromUnixTimeMilliseconds([long]$item.time)
            $lead = $recorded - $written
            if ($lead -gt [TimeSpan]::FromMinutes($Minutes)) {
                $ahead++
                if ($lead -gt $latest) { $latest = $lead }
                $byDay[$item.day] = 1 + [int]$byDay[$item.day]
            }
        }
    } while ($continuation)

    Write-Host "`n$total GPS fixes read from $Account/$Database/$Container" -ForegroundColor Cyan
    Write-Host "$ahead dated more than $Minutes minutes ahead of their last write"
    if ($ahead -gt 0) {
        Write-Host ('Furthest ahead: {0:N1} hours' -f $latest.TotalHours)
        if ($ShowDays) {
            Write-Host "`nPer day (the GPS fix's own day):"
            $byDay.GetEnumerator() | Sort-Object Name | ForEach-Object { '{0,8}  {1}' -f $_.Value, $_.Key }
        }
    }
}

function Invoke-VerifyLogbook {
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
}

function Invoke-ReprocessStays {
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
        $passages = Invoke-RestMethod 'https://www.svnasha.com/api/public/passages'
        $passageCount = @($passages.features).Count
        $stayCount = @($passages.stays).Count
        Write-Host "   public passages: $passageCount, public stays: $stayCount"
        $stats = Invoke-RestMethod 'https://www.svnasha.com/api/stats/lifetime'
        Write-Host ("   nights: anchor {0}, mooring {1}, marina {2}" -f $stats.nightsAtAnchor, $stats.nightsOnMooring, $stats.nightsInMarina)
        Write-Host ""; Write-Host "Done." -ForegroundColor Green
    }
    finally {
        Remove-Item Env:Nasha__Storage__CosmosEndpoint, Env:Nasha__Storage__BlobEndpoint, Env:Nasha__SecretStore__VaultName, Env:NASHA_OWNER_OBJECT_ID -ErrorAction SilentlyContinue
    }
}
$script:CommonParameters = @(
    'Verbose', 'Debug', 'ErrorAction', 'WarningAction', 'InformationAction',
    'ErrorVariable', 'WarningVariable', 'InformationVariable', 'OutVariable',
    'OutBuffer', 'PipelineVariable', 'ProgressAction')
$script:ActionParameters = @{
    'audit-counts' = @('Account', 'Container', 'Subscription', 'Top')
    'future-gps-fixes' = @(
        'Account', 'Database', 'Container', 'Subscription', 'Minutes',
        'ShowDays')
    'verify-logbook' = @('RepoRoot')
    'reprocess-stays' = @('Apply', 'RepoRoot')
}

function Assert-ActionParameters([string]$action, $bound) {
    if (-not $script:ActionParameters.ContainsKey($action)) { return }
    foreach ($name in $bound.Keys) {
        if ($name -eq 'Action' -or $script:CommonParameters -contains $name) {
            continue
        }
        if ($script:ActionParameters[$action] -notcontains $name) {
            Write-Host "-$name does not belong to the action '$action'. Nothing was done." -ForegroundColor Red
            exit 1
        }
    }
}

function Show-Usage {
    Write-Host 'Usage: Tests/Scripts/prod-checks.ps1 <action> [options]'
    Write-Host '  Actions: audit-counts | future-gps-fixes | verify-logbook'
    Write-Host '           | reprocess-stays'
    Write-Host '  Details: Get-Help Tests/Scripts/prod-checks.ps1 -Full'
}

if (-not $Action) { Show-Usage; exit 1 }
Assert-ActionParameters $Action $PSBoundParameters
switch ($Action) {
    'audit-counts' { Invoke-AuditCounts }
    'future-gps-fixes' { Invoke-FutureGpsFixes }
    'verify-logbook' { Invoke-VerifyLogbook }
    'reprocess-stays' { Invoke-ReprocessStays }
    default {
        Write-Host "Unknown action '$Action'." -ForegroundColor Red
        Show-Usage
        exit 1
    }
}
