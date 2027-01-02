<#
.SYNOPSIS
Builds the GeoNames PMTiles file and uploads it to the private basemap
container. Run from the project root, signed in with az login.

.DESCRIPTION
Usage: Tests/Scripts/basemap.ps1 <action> [options]
With no action, or an unknown one, it prints the usage and exits with 1.
Runbook: docs/guides/basemap-refresh.md. Each action writes one blob (two with -AlsoZip).

.PARAMETER Action
geonames-pmtiles  Downloads the GeoNames world file, converts it to a zoom 11
                  PMTiles file, and uploads it as geonames-<yyyymmdd>.pmtiles.
                  Use -SkipUpload to look at the file first (-Day,
                  -SkipDownload, -SkipUpload, -AlsoZip, -KeepGeoJson, -Force,
                  -TempDirectory).
geonames-upload   Uploads an already built PMTiles file, checks it has the
                  region property first, asks you to type the blob name, and
                  reads the size back. -WhatIf and -Confirm work only here; az account
                  set still runs under -WhatIf (-File, -BlobName, -Force).
                  geonames-pmtiles refuses -WhatIf and -Confirm.

.PARAMETER Day
geonames-pmtiles: the yyyymmdd in the blob name (default today, UTC).

.PARAMETER SkipDownload
geonames-pmtiles: reuse the zip already in .nasha-data/geonames.

.PARAMETER SkipUpload
geonames-pmtiles: everything except the upload.

.PARAMETER AlsoZip
geonames-pmtiles: also put the zip in the container as geonames-<day>.zip.

.PARAMETER KeepGeoJson
geonames-pmtiles: keep the GeoJSON lines file.

.PARAMETER TempDirectory
geonames-pmtiles: tippecanoe's temporary directory.

.PARAMETER Force
Overwrite a blob that already has that name.

.PARAMETER File
geonames-upload: the PMTiles file (default
.nasha-data/geonames/allCountries.pmtiles).

.PARAMETER BlobName
geonames-upload: geonames-yyyymmdd.pmtiles (default today, UTC).

.EXAMPLE
Tests/Scripts/basemap.ps1 geonames-pmtiles -SkipUpload
Tests/Scripts/basemap.ps1 geonames-upload -WhatIf
Tests/Scripts/basemap.ps1 geonames-upload -BlobName geonames-20261213.pmtiles -Force
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Position = 0)]
    [string]$Action,
    [string]$Day = ([DateTimeOffset]::UtcNow.ToString('yyyyMMdd')),
    [switch]$SkipDownload,
    [switch]$SkipUpload,
    [switch]$AlsoZip,
    [switch]$KeepGeoJson,
    [switch]$Force,
    [string]$TempDirectory = '',
    [string]$File = '.nasha-data/geonames/allCountries.pmtiles',
    [string]$BlobName = ('geonames-{0}.pmtiles' -f [DateTimeOffset]::UtcNow.ToString('yyyyMMdd')),
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [string]$Account = 'svnashastorage',
    [string]$Container = 'basemap',
    [string]$Subscription = 'sub-free'
)

function Invoke-GeonamesPmtiles {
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
}

function Invoke-GeonamesUpload {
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
    if ($fields -notcontains 'region') { throw "$path has no 'region' property (fields: $($fields -join ', ')). Build it with Tests/Scripts/basemap.ps1 geonames-pmtiles first." }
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
}
$script:CommonParameters = @(
    'Verbose', 'Debug', 'ErrorAction', 'WarningAction', 'InformationAction',
    'ErrorVariable', 'WarningVariable', 'InformationVariable', 'OutVariable',
    'OutBuffer', 'PipelineVariable', 'ProgressAction')
$script:ActionParameters = @{
    'geonames-pmtiles' = @(
        'Day', 'SkipDownload', 'SkipUpload', 'AlsoZip', 'KeepGeoJson',
        'Force', 'TempDirectory', 'RepoRoot', 'Account', 'Container',
        'Subscription')
    'geonames-upload' = @(
        'File', 'BlobName', 'Force', 'RepoRoot', 'Account', 'Container',
        'Subscription', 'WhatIf', 'Confirm')
}

function Assert-ActionParameters([string]$action, $bound) {
    if (-not $script:ActionParameters.ContainsKey($action)) { return }
    if ($action -eq 'geonames-pmtiles') {
        foreach ($name in 'WhatIf', 'Confirm') {
            if ($bound.ContainsKey($name)) {
                Write-Host "-$name is not supported by geonames-pmtiles: it runs native commands that ignore it. Only geonames-upload supports -WhatIf and -Confirm." -ForegroundColor Red
                exit 1
            }
        }
    }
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
    Write-Host 'Usage: Tests/Scripts/basemap.ps1 <action> [options]'
    Write-Host '  Actions: geonames-pmtiles | geonames-upload'
    Write-Host '  Details: Get-Help Tests/Scripts/basemap.ps1 -Full'
}

if (-not $Action) { Show-Usage; exit 1 }
Assert-ActionParameters $Action $PSBoundParameters
switch ($Action) {
    'geonames-pmtiles' { Invoke-GeonamesPmtiles }
    'geonames-upload' { Invoke-GeonamesUpload }
    default {
        Write-Host "Unknown action '$Action'." -ForegroundColor Red
        Show-Usage
        exit 1
    }
}
