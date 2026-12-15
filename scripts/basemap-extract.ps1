<#
.SYNOPSIS
  LOCAL DEVELOPMENT ONLY: not used for production. Extracts the Nasha basemap (BVI to Florida by default) from the daily
  Protomaps build into one PMTiles file for NashaWeb in Local mode. Production's map is the world build copied in Azure
  (docs/architecture/mapping/basemap-and-places.md, Operations).

.DESCRIPTION
  Wraps `pmtiles extract` (brew install pmtiles). Writes to <repo>/.nasha-data/basemap, first under a temporary name and then
  renames when finished, so a failed or interrupted run never leaves a half file under the real name. Refuses to overwrite
  an existing file without -Force. Prints sizes and counts only. See docs/architecture/mapping/basemap-and-places.md.

.PARAMETER Day      Build day as yyyyMMdd. Default: yesterday (UTC).
.PARAMETER Bbox     min_lon,min_lat,max_lon,max_lat. Default: -81.5,17.5,-63.5,27.5
.PARAMETER MaxZoom  Highest zoom to keep. Default: 15
.PARAMETER Name     Output file name inside the folder. Default: bvi-fll.pmtiles
.PARAMETER Force    Replace an existing file.
.PARAMETER DryRun   Show what would run (pmtiles extract --dry-run) and write nothing.

.EXAMPLE
  pwsh scripts/basemap-extract.ps1 -DryRun
  pwsh scripts/basemap-extract.ps1 -Day 20261209 -Force
#>
[CmdletBinding()]
param(
    [string]$Day = [DateTimeOffset]::UtcNow.AddDays(-1).ToString('yyyyMMdd'),
    [string]$Bbox = '-81.5,17.5,-63.5,27.5',
    [int]$MaxZoom = 15,
    [string]$Name = 'bvi-fll.pmtiles',
    [switch]$Force,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

if ($Day -notmatch '^\d{8}$') { throw "-Day must be yyyyMMdd, got '$Day'." }
if ($Name -ne [IO.Path]::GetFileName($Name) -or $Name -notlike '*.pmtiles') { throw '-Name must be a bare file name ending in .pmtiles.' }
if ($Bbox -notmatch '^-?\d+(\.\d+)?(,-?\d+(\.\d+)?){3}$') { throw '-Bbox must be min_lon,min_lat,max_lon,max_lat.' }
if (-not (Get-Command pmtiles -ErrorAction SilentlyContinue)) { throw 'pmtiles not found. Install it with: brew install pmtiles' }

$source = "https://build.protomaps.com/$Day.pmtiles"
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) '.nasha-data/basemap'
$target = Join-Path $folder $Name
$partial = "$target.partial"

if ((Test-Path $target) -and -not $Force -and -not $DryRun) {
    throw "$target already exists ($([math]::Round((Get-Item $target).Length / 1MB)) MB). Use -Force to replace it."
}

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
    Move-Item -Force $partial $target
}
finally {
    if (Test-Path $partial) { Remove-Item $partial }
}

Write-Host "Wrote $target ($([math]::Round((Get-Item $target).Length / 1MB)) MB, build $Day, maxzoom $MaxZoom)"
