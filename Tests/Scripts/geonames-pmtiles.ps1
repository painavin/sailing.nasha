# Downloads the GeoNames world file, converts it to a zoom 11 PMTiles file, and uploads it to the private `basemap` container as geonames-<yyyymmdd>.pmtiles.
# Runbook: docs/guides/basemap-refresh.md. Run it on the Mac, signed in with `az login`; it writes only that one blob.
# Usage (from the project root):
#   Tests/Scripts/geonames-pmtiles.ps1                      # download, convert, check, upload under today's UTC date
#   Tests/Scripts/geonames-pmtiles.ps1 -SkipUpload          # everything except the upload (look at the file first)
#   Tests/Scripts/geonames-pmtiles.ps1 -SkipDownload        # reuse the zip already in .nasha-data/geonames
#   Tests/Scripts/geonames-pmtiles.ps1 -Day 20261213        # the date used in the blob name
#   Tests/Scripts/geonames-pmtiles.ps1 -AlsoZip             # also put the zip in the container as geonames-<day>.zip (section 3c)
#   Tests/Scripts/geonames-pmtiles.ps1 -Force               # overwrite a blob that already has that name
[CmdletBinding()]
param(
    [string]$Day = ([DateTimeOffset]::UtcNow.ToString('yyyyMMdd')),
    [switch]$SkipDownload,
    [switch]$SkipUpload,
    [switch]$AlsoZip,
    [switch]$KeepGeoJson,
    [switch]$Force,
    [string]$TempDirectory = '',
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$Account = 'svnashastorage',
    [string]$Container = 'basemap',
    [string]$Subscription = 'sub-free'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Step([string]$text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Run([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed with exit code $LASTEXITCODE." }
}

foreach ($tool in 'curl', 'unzip', 'awk', 'tippecanoe', 'az') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on the path (for tippecanoe: brew install tippecanoe)." }
}
if ($Day -notmatch '^[0-9]{8}$') { throw "-Day must be yyyymmdd, not '$Day'." }

$work = Join-Path $RepoRoot '.nasha-data/geonames'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$zip = Join-Path $work 'allCountries.zip'
$awkFile = Join-Path $work 'geonames-to-geojsonl.awk'
$geojsonl = Join-Path $work 'allCountries.geojsonl'
$pmtiles = Join-Path $work 'allCountries.pmtiles'
$blob = "geonames-$Day.pmtiles"
$url = 'https://download.geonames.org/export/dump/allCountries.zip'
$started = Get-Date

# 1. Download (skipped when the local zip is already the size GeoNames reports).
if (-not $SkipDownload) {
    Step 'Download allCountries.zip'
    $head = (& curl -sIL $url) -join "`n"
    $remoteSize = if ($head -match '(?im)^content-length:\s*(\d+)') { [long]$Matches[1] } else { 0 }
    if ($remoteSize -gt 0 -and (Test-Path $zip) -and (Get-Item $zip).Length -eq $remoteSize) {
        Write-Host "Already downloaded ($remoteSize bytes)."
    }
    else {
        Run 'The download' { & curl -L -C - -o $zip $url }
    }
}
if (-not (Test-Path $zip)) { throw "No zip at $zip." }
Write-Host ("Zip: {0:N0} bytes" -f (Get-Item $zip).Length)

# 2. Convert to one GeoJSON Feature per line. The awk program is a file so no shell quoting can change it.
Step 'Convert to GeoJSON lines'
@'
BEGIN { FS = "\t" }
# Pass 1 (the file's first read): the names of the first-level areas (class A, code ADM1) by "<country>.<admin1 code>".
FNR == NR {
    if ($7 == "A" && $8 == "ADM1") { admin1[$9 "." $11] = $2 }
    next
}
# Pass 2: one GeoJSON Feature per place, with region set to its first-level area name or "".
{
    n = $2
    gsub(/\\/, "\\\\", n)
    gsub(/"/, "\\\"", n)
    r = admin1[$9 "." $11]
    gsub(/\\/, "\\\\", r)
    gsub(/"/, "\\\"", r)
    p = ($15 == "" ? 0 : $15)
    printf "{\"type\":\"Feature\",\"geometry\":{\"type\":\"Point\",\"coordinates\":[%s,%s]},\"properties\":{\"id\":%s,\"name\":\"%s\",\"class\":\"%s\",\"code\":\"%s\",\"country\":\"%s\",\"region\":\"%s\",\"population\":%s}}\n", $6, $5, $1, n, $7, $8, $9, r, p
}
'@ | Set-Content -Path $awkFile -Encoding utf8NoBOM
# The program reads the file twice (the first-level area names, then the places), so it is unzipped once beside the zip.
$plain = Join-Path $work 'allCountries.txt'
Run 'The conversion' { & /bin/sh -c 'unzip -p "$0" allCountries.txt > "$3" && awk -f "$1" "$3" "$3" > "$2" && rm "$3"' $zip $awkFile $geojsonl $plain }
$lines = [long]((& /bin/sh -c 'wc -l < "$0"' $geojsonl).Trim())
$first = Get-Content $geojsonl -TotalCount 1
Write-Host ("Lines: {0:N0}" -f $lines)
Write-Host $first.Substring(0, [math]::Min(200, $first.Length))
if ($lines -lt 12000000) { throw "Only $lines lines; the world file has about 13.5 million. Stopping before the tiles are built." }
if ($first -notmatch '^\{"type":"Feature","geometry":\{"type":"Point","coordinates":\[-?[0-9.]+,-?[0-9.]+\]\},"properties":\{"id":[0-9]+,') { throw 'The first line is not the expected GeoJSON Feature. Stopping.' }

# 3. Tiles: zoom 11 only, nothing dropped.
Step 'Build the tiles with tippecanoe'
$arguments = @('-o', $pmtiles, '-l', 'places', '-Z11', '-z11', '--no-feature-limit', '--no-tile-size-limit', '--read-parallel', '--force')
if ($TempDirectory) { $arguments += @('--temporary-directory', $TempDirectory) }
Run 'tippecanoe' { & tippecanoe @arguments $geojsonl }
$size = (Get-Item $pmtiles).Length
Write-Host ("PMTiles: {0:N0} bytes ({1:N0} MB)" -f $size, ($size / 1MB))
if ($size -gt 600MB) { throw "The file is $size bytes, over the 600 MB limit. Stopping before the upload." }
if ($size -lt 200MB -or $size -gt 2GB) { throw "The file is $size bytes; about 420 MB was expected. Stopping before the upload." }
if (Get-Command pmtiles -ErrorAction SilentlyContinue) { & pmtiles show $pmtiles | Select-Object -First 12 }

if (-not $KeepGeoJson) { Remove-Item $geojsonl -Force; Write-Host 'Deleted the GeoJSON lines file (-KeepGeoJson keeps it).' }

# 4. Upload and read back.
if ($SkipUpload) { Write-Host "`nSkipped the upload. The file is $pmtiles" -ForegroundColor Yellow; return }
Step "Upload as $blob"
Run 'az account set' { & az account set --subscription $Subscription }
$exists = (& az storage blob exists --account-name $Account --auth-mode login -c $Container -n $blob --query exists -o tsv)
if ($LASTEXITCODE -ne 0) { throw 'Could not check the container (are you signed in with az login, with Storage Blob Data Contributor?).' }
if ($exists -eq 'true' -and -not $Force) { throw "$blob already exists in $Container. Use -Force to overwrite it, or -Day for another date." }
Run 'The upload' { & az storage blob upload --account-name $Account --auth-mode login --overwrite -f $pmtiles -c $Container -n $blob --no-progress }
$remote = [long](& az storage blob show --account-name $Account --auth-mode login -c $Container -n $blob --query properties.contentLength -o tsv)
if ($remote -ne $size) { throw "The uploaded blob is $remote bytes but the local file is $size." }
Write-Host "Uploaded $blob ($remote bytes), read back the same size." -ForegroundColor Green

if ($AlsoZip) {
    $zipBlob = "geonames-$Day.zip"
    $zipExists = (& az storage blob exists --account-name $Account --auth-mode login -c $Container -n $zipBlob --query exists -o tsv)
    if ($zipExists -eq 'true' -and -not $Force) { Write-Host "$zipBlob already exists; left as it is." }
    else { Run 'The zip upload' { & az storage blob upload --account-name $Account --auth-mode login --overwrite -f $zip -c $Container -n $zipBlob --no-progress }; Write-Host "Uploaded $zipBlob." -ForegroundColor Green }
}

Write-Host ("`nDone in {0:N0} minutes. GeoNames is CC BY 4.0: credit it wherever a name from this file is shown." -f ((Get-Date) - $started).TotalMinutes)
