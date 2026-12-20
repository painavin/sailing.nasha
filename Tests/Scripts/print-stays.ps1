# Takes ONLY the coordinates of the Stays from the LOCAL database and prints what the GeoNames index holds around each one. Screen only, nothing is saved.
# Usage (from the project root):
#   Tests/Scripts/print-stays.ps1                       # the first 20 Stays by start time, the nearest place of each kind within 3 km of each
#   Tests/Scripts/print-stays.ps1 -Limit 5 -PerKind 3 -RadiusKm 5
#   Tests/Scripts/print-stays.ps1 -Latest               # the newest Stays instead of the oldest
#   Tests/Scripts/print-stays.ps1 -Kind marina,anchorage # only these kinds (marina, anchorage, harbour, bay, island, town, region, other)
#   Tests/Scripts/print-stays.ps1 -Index /path/to/geonames-20261213    # default: the newest folder in .nasha-data/geonames/index
# Reads a COPY of .nasha-data/localdb/nasha.db (the original is never opened) with the sqlite3 command line tool, and the cell files of the GeoNames index.
[CmdletBinding()]
param(
    [int]$Limit = 20,
    [int]$PerKind = 1,
    [double]$RadiusKm = 3,
    [string[]]$Kind = @(),
    [switch]$Latest,
    [string]$Index = '',
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-CellName([double]$latitude, [double]$longitude) {
    $latCell = [int][math]::Floor($latitude)
    $lonCell = [int][math]::Floor($longitude)
    $ns = if ($latCell -ge 0) { 'n' } else { 's' }
    $ew = if ($lonCell -ge 0) { 'e' } else { 'w' }
    return '{0}{1:00}_{2}{3:000}' -f $ns, [math]::Abs($latCell), $ew, [math]::Abs($lonCell)
}

function Get-DistanceM([double]$lat1, [double]$lon1, [double]$lat2, [double]$lon2) {
    $rad = [math]::PI / 180
    $dLat = ($lat2 - $lat1) * $rad
    $dLon = ($lon2 - $lon1) * $rad
    $a = [math]::Pow([math]::Sin($dLat / 2), 2) + [math]::Cos($lat1 * $rad) * [math]::Cos($lat2 * $rad) * [math]::Pow([math]::Sin($dLon / 2), 2)
    return 2 * 6371008.8 * [math]::Asin([math]::Min(1.0, [math]::Sqrt($a)))
}

# sqlite3 -json and the index both leave out a null value, and strict mode makes a missing property an error.
function Get-Prop($row, [string]$name) {
    $property = $row.PSObject.Properties[$name]
    if ($property) { return $property.Value }
    return $null
}

# The places in the 3 x 3 block of cells around a point, so a place just over a cell edge is found (enough for a radius up to about 100 km).
$cellCache = @{}
function Get-NearbyPlaces([string]$indexDir, [double]$latitude, [double]$longitude) {
    $found = [System.Collections.Generic.List[object]]::new()
    foreach ($latStep in -1, 0, 1) {
        foreach ($lonStep in -1, 0, 1) {
            $name = Get-CellName ($latitude + $latStep) ($longitude + $lonStep)
            if (-not $cellCache.ContainsKey($name)) {
                $file = Join-Path $indexDir "$name.json"
                $cellCache[$name] = if (Test-Path $file) { (Get-Content $file -Raw | ConvertFrom-Json).places } else { @() }
            }
            foreach ($place in $cellCache[$name]) { $found.Add($place) }
        }
    }
    return $found
}

$source = Join-Path $RepoRoot '.nasha-data/localdb/nasha.db'
if (-not (Test-Path $source)) { throw "No local database at $source" }
if (-not (Get-Command sqlite3 -ErrorAction SilentlyContinue)) { throw 'The sqlite3 command line tool is not on the path.' }

if (-not $Index) {
    $indexRoot = Join-Path $RepoRoot '.nasha-data/geonames/index'
    if (Test-Path $indexRoot) {
        $newest = Get-ChildItem $indexRoot -Directory -Filter 'geonames-*' | Sort-Object Name -Descending | Select-Object -First 1
        if ($newest) { $Index = $newest.FullName }
    }
}
if (-not $Index -or -not (Test-Path (Join-Path $Index 'manifest.json'))) { throw 'No GeoNames index found: build one with `places index build`, or pass -Index <folder>.' }

$copy = Join-Path ([System.IO.Path]::GetTempPath()) ("nasha-stays-{0}.db" -f [guid]::NewGuid().ToString('N'))
try {
    Copy-Item $source $copy
    foreach ($suffix in '-wal', '-shm') { if (Test-Path ($source + $suffix)) { Copy-Item ($source + $suffix) ($copy + $suffix) } }

    $order = if ($Latest) { 'DESC' } else { 'ASC' }
    # A Stay's centre is the position its start and end share; the stored segment id is segment:<vessel>:stay:<start ms>.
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

$stayNumber = 0
foreach ($point in $points) {
    $stayNumber++
    $latitude = [double]$point.latitude
    $longitude = [double]$point.longitude
    Write-Host ("`n#{0}  {1:F5}, {2:F5}" -f $stayNumber, $latitude, $longitude) -ForegroundColor Cyan
    $places = Get-NearbyPlaces $Index $latitude $longitude |
        ForEach-Object {
            [pscustomobject][ordered]@{
                Name       = $_.name
                Kind       = $_.kind
                Code       = '{0}.{1}' -f $_.class, $_.code
                Country    = Get-Prop $_ 'country'
                Population = Get-Prop $_ 'population'
                Metres     = [math]::Round((Get-DistanceM $latitude $longitude $_.lat $_.lon))
            }
        } |
        Where-Object { $_.Metres -le $RadiusKm * 1000 -and ($Kind.Count -eq 0 -or $_.Kind -in $Kind) } |
        Sort-Object Metres |
        Group-Object Kind |
        ForEach-Object { $_.Group | Select-Object -First $PerKind } |
        Sort-Object Metres
    if (-not $places) { Write-Host "  nothing within $RadiusKm km" } else { $places | Format-Table -AutoSize | Out-String -Width 200 | Write-Host }
}
Write-Host "`nPlaces from $(Split-Path $Index -Leaf) (GeoNames, CC BY 4.0)."
