# Uploads an already built GeoNames PMTiles file to the private `basemap` container, checks it has the `region` property first, and reads the size back.
# Runbook: docs/guides/basemap-refresh.md. Run it on the Mac, signed in with `az login`; it writes only the one blob you name.
# Usage (from the project root):
#   Tests/Scripts/geonames-upload.ps1 -WhatIf                                # shows what it would do, changes nothing
#   Tests/Scripts/geonames-upload.ps1                                        # upload allCountries.pmtiles as geonames-<today>.pmtiles (a NEW name; choose it in Settings after)
#   Tests/Scripts/geonames-upload.ps1 -BlobName geonames-20261213.pmtiles -Force   # overwrite that existing blob
# After an overwrite the running apps still hold the old file's header until they restart: prefer a new dated name and choose it in Settings.
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$File = '.nasha-data/geonames/allCountries.pmtiles',
    [string]$BlobName = ('geonames-{0}.pmtiles' -f [DateTimeOffset]::UtcNow.ToString('yyyyMMdd')),
    [switch]$Force,
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$Account = 'svnashastorage',
    [string]$Container = 'basemap',
    [string]$Subscription = 'sub-free'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($BlobName -notmatch '^geonames-\d{8}\.pmtiles$') { throw "-BlobName must look like geonames-yyyymmdd.pmtiles, got '$BlobName'." }
foreach ($tool in 'az', 'pmtiles') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool not found on the path." }
}

$path = if ([IO.Path]::IsPathRooted($File)) { $File } else { Join-Path $RepoRoot $File }
if (-not (Test-Path $path)) { throw "$path does not exist." }
$localBytes = (Get-Item $path).Length

# The file must carry the region property, or a US place reads "United States" instead of its state.
$fields = (& pmtiles show $path --metadata | ConvertFrom-Json).vector_layers | ForEach-Object { $_.fields.PSObject.Properties.Name }
if ($fields -notcontains 'region') { throw "$path has no 'region' property (fields: $($fields -join ', ')). Build it with Tests/Scripts/geonames-pmtiles.ps1 first." }
Write-Host ("File   : {0} ({1:N0} bytes, fields: {2})" -f $path, $localBytes, ($fields -join ', '))

& az account set --subscription $Subscription
$existing = & az storage blob show --account-name $Account --auth-mode login -c $Container -n $BlobName --query 'properties.contentLength' -o tsv 2>$null
if ($LASTEXITCODE -eq 0 -and $existing) {
    Write-Host ("Blob   : {0}/{1} already exists ({2:N0} bytes)." -f $Container, $BlobName, [int64]$existing)
    if (-not $Force) { throw "The blob exists. Choose another -BlobName (a new dated name is safer) or pass -Force to overwrite it." }
    Write-Warning 'Overwriting a blob the apps may have open: restart them (or choose a new file name in Settings) so they drop the old header.'
}
else {
    Write-Host ("Blob   : {0}/{1} (new)" -f $Container, $BlobName)
}

if (-not $PSCmdlet.ShouldProcess("$Account/$Container/$BlobName", "Upload $localBytes bytes")) { return }

$typed = (Read-Host "Type $BlobName to confirm the upload").Trim()
if ($typed -ne $BlobName -and $typed -ne "$Container/$BlobName") { throw "Not confirmed (expected $BlobName); nothing uploaded." }

& az storage blob upload --account-name $Account --auth-mode login --overwrite -f $path -c $Container -n $BlobName
if ($LASTEXITCODE -ne 0) { throw "az storage blob upload failed with exit code $LASTEXITCODE." }

$remoteBytes = [int64](& az storage blob show --account-name $Account --auth-mode login -c $Container -n $BlobName --query 'properties.contentLength' -o tsv)
if ($remoteBytes -ne $localBytes) { throw "Read back $remoteBytes bytes, expected $localBytes." }
Write-Host ("Done: {0}/{1}, {2:N0} bytes, read back equal." -f $Container, $BlobName, $remoteBytes) -ForegroundColor Green
Write-Host "Next: Settings, Map and tracking, Basemap: choose '$BlobName' in 'GeoNames file in use' and save. No Reprocess is needed for the heading."
