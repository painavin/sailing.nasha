# Counts the stored GPS fixes dated more than 15 minutes ahead of the time they
# were written. A GPS fix has no receipt time of its own, so this uses the
# `_ts` that Cosmos DB stamps on every item at each write. Read only: it runs
# one SELECT of two numbers per GPS fix and prints counts, never a position.
# Reference: docs/architecture/tracking/position-data.md (the future limit).
# Usage (from the project root), signed in with `az login`:
#   Tests/Scripts/count-future-gps-fixes.ps1
#   Tests/Scripts/count-future-gps-fixes.ps1 -Minutes 15 -ShowDays
# Reading needs a Cosmos DB data-plane read role on the account; without it the
# script says so. An imported GPS fix is written after it was recorded, so it
# never counts; an item rewritten later (a retry) shows its last write.
[CmdletBinding()]
param(
    [string]$Account = 'svnasha-cosmos',
    [string]$Database = 'nasha',
    [string]$Container = 'telemetry',
    [string]$Subscription = 'sub-free',
    [int]$Minutes = 15,
    [switch]$ShowDays
)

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
