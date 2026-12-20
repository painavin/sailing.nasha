# LOCAL TRIAL ONLY: cuts the Seamap seamark tiles for the same area as the basemap (BVI to Florida) out of Open Waters' dated planet archive, by byte range, into .nasha-data/basemap/seamap-bvi-fll.pmtiles.
# Needs `brew install pmtiles`. Never downloads the 30 GB planet file; writes a .partial file first and renames it when finished.
# Usage (from the project root):
#   Tests/Scripts/seamap-extract.ps1 -DryRun           # shows the tiles and bytes it would read, writes nothing
#   Tests/Scripts/seamap-extract.ps1                   # the latest build
#   Tests/Scripts/seamap-extract.ps1 -Day 2026-12-07 -Force
# Credit when shown: "© Open Waters: Seamap" and "© OpenStreetMap contributors" (README of github.com/openwatersio/seamap).
[CmdletBinding()]
param(
    [string]$Day = '',
    [string]$Bbox = '-81.5,17.5,-63.5,27.5',
    [int]$MaxZoom = 14,
    [string]$Name = 'seamap-bvi-fll.pmtiles',
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path,
    [switch]$Force,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not (Get-Command pmtiles -ErrorAction SilentlyContinue)) { throw 'pmtiles not found. Install it with: brew install pmtiles' }
if ($Bbox -notmatch '^-?\d+(\.\d+)?(,-?\d+(\.\d+)?){3}$') { throw '-Bbox must be min_lon,min_lat,max_lon,max_lat.' }
if ($Name -ne [IO.Path]::GetFileName($Name) -or $Name -notlike '*.pmtiles') { throw '-Name must be a bare file name ending in .pmtiles.' }

if (-not $Day) {
    # The build day is in the TileJSON description: "Open Waters Seamap 2026-12-07, from OpenStreetMap data ...".
    $raw = (Invoke-WebRequest -Uri 'https://tiles.openwaters.io/seamap/tiles.json' -UserAgent 'svnasha-local-trial/1.0 (https://sailingnasha.com)').Content
    if ($raw -notmatch '"description":"Open Waters Seamap (\d{4}-\d{2}-\d{2})') { throw 'No build day found in the TileJSON description.' }
    $Day = $Matches[1]
}
if ($Day -notmatch '^\d{4}-\d{2}-\d{2}$') { throw "-Day must be yyyy-MM-dd, got '$Day'." }

$source = "https://tiles.openwaters.io/seamap/$Day.pmtiles"
$folder = Join-Path $RepoRoot '.nasha-data/basemap'
$target = Join-Path $folder $Name
$partial = "$target.partial"
if ((Test-Path $target) -and -not $Force -and -not $DryRun) { throw "$target already exists. Use -Force to replace it." }

$arguments = @('extract', $source, $partial, "--bbox=$Bbox", "--maxzoom=$MaxZoom")
if ($DryRun) {
    Write-Host "Dry run: pmtiles extract $source -> $target (bbox $Bbox, maxzoom $MaxZoom)"
    & pmtiles @arguments --dry-run
    return
}

New-Item -ItemType Directory -Force -Path $folder | Out-Null
if (Test-Path $partial) { Remove-Item $partial }
try {
    & pmtiles @arguments
    if ($LASTEXITCODE -ne 0) { throw "pmtiles extract failed with exit code $LASTEXITCODE." }
    Move-Item -Path $partial -Destination $target -Force
}
finally {
    if (Test-Path $partial) { Remove-Item $partial -Force }
}
Write-Host ("Wrote {0} ({1:N0} MB). Layers:" -f $target, ((Get-Item $target).Length / 1MB)) -ForegroundColor Green
& pmtiles show $target | Select-Object -First 20
