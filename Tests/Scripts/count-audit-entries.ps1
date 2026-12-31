# Counts the entries in the production `audit` blob container: in total, per
# vessel and per action, with the first and last day. Read only: it lists and
# downloads blobs to a temporary folder and changes nothing in Azure.
# Reference: docs/architecture/common/storage.md section 2 (the audit container).
# Usage (from the project root), signed in with `az login`:
#   Tests/Scripts/count-audit-entries.ps1
#   Tests/Scripts/count-audit-entries.ps1 -Top 40
# Reading blobs needs the Storage Blob Data Reader role on the account; without
# it the script says so.
[CmdletBinding()]
param(
    [string]$Account = 'svnashastorage',
    [string]$Container = 'audit',
    [string]$Subscription = 'sub-free',
    [int]$Top = 25
)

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
