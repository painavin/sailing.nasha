# For each Stay, prints the named point features a PMTiles file holds near the Stay's coordinates. Only the coordinates come from the LOCAL database. Screen only, nothing is saved.
# Run it on two files to compare them, for example:
#   Tests/Scripts/stay-features.ps1 -File .nasha-data/geonames/allCountries.pmtiles -Zoom 11 -Layer places                 # the GeoNames tiles we built
#   Tests/Scripts/stay-features.ps1 -File .nasha-data/basemap/bvi-fll.pmtiles -Zoom 14 -Layer places,pois                   # the Protomaps basemap (OpenStreetMap)
# Options: -Limit <stays> (20), -RadiusKm (3), -PerStay <features per Stay> (15), -Latest (the newest Stays).
# Needs the `pmtiles`-aware tippecanoe-decode (brew install tippecanoe) and sqlite3. Reads a COPY of .nasha-data/localdb/nasha.db.
# The Zoom must be one the file holds: the GeoNames file has only zoom 11; the basemap has zooms 0 to 15 (its points of interest are at the higher ones).
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$File,
    [Parameter(Mandatory)][int]$Zoom,
    [string[]]$Layer = @('places'),
    [int]$Limit = 20,
    [int]$PerStay = 15,
    [double]$RadiusKm = 3,
    [switch]$Latest,
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Layer = @($Layer | ForEach-Object { $_ -split ',' } | Where-Object { $_ })  # a comma list can arrive as one string

function Get-DistanceM([double]$lat1, [double]$lon1, [double]$lat2, [double]$lon2) {
    $rad = [math]::PI / 180
    $dLat = ($lat2 - $lat1) * $rad
    $dLon = ($lon2 - $lon1) * $rad
    $a = [math]::Pow([math]::Sin($dLat / 2), 2) + [math]::Cos($lat1 * $rad) * [math]::Cos($lat2 * $rad) * [math]::Pow([math]::Sin($dLon / 2), 2)
    return 2 * 6371008.8 * [math]::Asin([math]::Min(1.0, [math]::Sqrt($a)))
}

function Get-TileX([double]$longitude, [int]$zoom) { [int][math]::Floor(($longitude + 180) / 360 * [math]::Pow(2, $zoom)) }
function Get-TileY([double]$latitude, [int]$zoom) {
    $rad = $latitude * [math]::PI / 180
    [int][math]::Floor((1 - [math]::Log([math]::Tan($rad) + 1 / [math]::Cos($rad)) / [math]::PI) / 2 * [math]::Pow(2, $zoom))
}

# A property that is absent reads as null (strict mode makes a missing property an error).
function Get-Prop($row, [string]$name) {
    $property = $row.PSObject.Properties[$name]
    if ($property) { return $property.Value }
    return $null
}

if (-not (Test-Path $File)) { throw "No file at $File" }
foreach ($tool in 'sqlite3', 'tippecanoe-decode') { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on the path." } }

$source = Join-Path $RepoRoot '.nasha-data/localdb/nasha.db'
if (-not (Test-Path $source)) { throw "No local database at $source" }
$copy = Join-Path ([System.IO.Path]::GetTempPath()) ("nasha-stays-{0}.db" -f [guid]::NewGuid().ToString('N'))
try {
    Copy-Item $source $copy
    foreach ($suffix in '-wal', '-shm') { if (Test-Path ($source + $suffix)) { Copy-Item ($source + $suffix) ($copy + $suffix) } }
    $order = if ($Latest) { 'DESC' } else { 'ASC' }
    $sql = @"
SELECT coalesce(json_extract(body,'`$.centre.latitude'), json_extract(body,'`$.startPosition.latitude')) AS latitude,
       coalesce(json_extract(body,'`$.centre.longitude'), json_extract(body,'`$.startPosition.longitude')) AS longitude
FROM documents
WHERE type = 'segment' AND id LIKE 'segment:%:stay:%'
ORDER BY json_extract(body,'`$.start') $order
LIMIT $Limit;
"@
    $json = & sqlite3 -json $copy $sql
    if ($LASTEXITCODE -ne 0) { throw "sqlite3 failed with exit code $LASTEXITCODE." }
    if (-not $json) { Write-Host 'No Stays in the local database.'; return }
    $points = ($json -join "`n") | ConvertFrom-Json
}
finally {
    foreach ($path in $copy, ($copy + '-wal'), ($copy + '-shm')) { if (Test-Path $path) { Remove-Item $path -Force } }
}

$tileCache = @{}
function Get-TileFeatures([string]$layerName, [int]$x, [int]$y) {
    $key = "$layerName/$x/$y"
    if (-not $tileCache.ContainsKey($key)) {
        $text = (& tippecanoe-decode -l $layerName $File $Zoom $x $y 2>$null) -join "`n"
        $found = [System.Collections.Generic.List[object]]::new()
        if ($text.Trim()) {
            $tile = $text | ConvertFrom-Json
            foreach ($collection in $tile.features) { foreach ($feature in $collection.features) { $found.Add($feature) } }
        }
        $tileCache[$key] = $found
    }
    return $tileCache[$key]
}

$stayNumber = 0
foreach ($point in $points) {
    $stayNumber++
    $latitude = [double]$point.latitude
    $longitude = [double]$point.longitude
    Write-Host ("`n#{0}  {1:F5}, {2:F5}" -f $stayNumber, $latitude, $longitude) -ForegroundColor Cyan

    # The tiles that cover the circle of the radius around the point.
    $dLat = $RadiusKm * 1000 / 111320
    $dLon = $RadiusKm * 1000 / (111320 * [math]::Cos($latitude * [math]::PI / 180))
    $xMin = Get-TileX ($longitude - $dLon) $Zoom; $xMax = Get-TileX ($longitude + $dLon) $Zoom
    $yMin = Get-TileY ($latitude + $dLat) $Zoom; $yMax = Get-TileY ($latitude - $dLat) $Zoom

    $seen = @{}
    $rows = foreach ($layerName in $Layer) {
        foreach ($x in $xMin..$xMax) {
            foreach ($y in $yMin..$yMax) {
                foreach ($feature in (Get-TileFeatures $layerName $x $y)) {
                    if ($feature.geometry.type -ne 'Point') { continue }
                    $properties = $feature.properties
                    $name = Get-Prop $properties 'name'
                    if (-not $name) { continue }
                    $lon = [double]$feature.geometry.coordinates[0]
                    $lat = [double]$feature.geometry.coordinates[1]
                    $metres = [math]::Round((Get-DistanceM $latitude $longitude $lat $lon))
                    if ($metres -gt $RadiusKm * 1000) { continue }
                    $dedupe = "{0}|{1:F5}|{2:F5}" -f $name, $lat, $lon   # a tile carries a border of its neighbours' points
                    if ($seen.ContainsKey($dedupe)) { continue }
                    $seen[$dedupe] = $true
                    $info = ($properties.PSObject.Properties | Where-Object { $_.Name -notmatch '^(name|name:.*|id|population|wikidata|wikipedia|pmap:.*_rank)$' } |
                        ForEach-Object { '{0}={1}' -f $_.Name, $_.Value }) -join ' '
                    [pscustomobject][ordered]@{ Layer = $layerName; Name = $name; Metres = $metres; Info = $(if ($info.Length -gt 70) { $info.Substring(0, 70) } else { $info }) }
                }
            }
        }
    }
    $rows = @($rows | Sort-Object Metres | Select-Object -First $PerStay)
    if ($rows.Count -eq 0) { Write-Host "  nothing named within $RadiusKm km" } else { $rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host }
}
Write-Host "`n$(Split-Path $File -Leaf), zoom $Zoom, layers $($Layer -join ', ')."
